using TaneHesap.Application.Common;
using TaneHesap.Application.Common.Exceptions;
using TaneHesap.Application.Common.Interfaces;
using TaneHesap.Domain.Entities;
using TaneHesap.Domain.Enums;

namespace TaneHesap.Application.Pos;

/// <summary>
/// Kasa: masa ekranı ve adisyon işlemleri (kalem ekleme, iptal/ikram, indirim, taşıma/birleştirme/bölme, ödeme,
/// kapanış). Kurallar: kaydedilmiş kalem silinmez (gerekçeli iptal/ikram); hiçbir işlem adisyonu ödenmiş tutarın
/// altına düşüremez; tamamı ödenen adisyon kapanır ve satışları gün sonu kayıtlarına işlenir (IPosSalesPoster).
/// bkz. Proje Raporu bölüm 3.17.
/// </summary>
public interface IPosTicketService
{
    Task<PosFloorDto> GetFloorAsync(Guid businessId, CancellationToken ct = default);

    Task<PosTicketDto> GetAsync(Guid businessId, Guid ticketId, CancellationToken ct = default);

    /// <summary>İş günleri aralığında kapanmış (ödenmiş / satışsız kapatılmış) adisyonlar — yönetim ekranı.</summary>
    Task<List<PosTicketDto>> GetHistoryAsync(Guid businessId, DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);

    Task<PosTicketDto> OpenAsync(Guid businessId, OpenTicketRequest request, Guid userId, CancellationToken ct = default);

    Task<PosTicketDto> AddLinesAsync(Guid businessId, Guid ticketId, AddTicketLinesRequest request, Guid userId, CancellationToken ct = default);

    Task<PosTicketDto> VoidLineAsync(Guid businessId, Guid ticketId, Guid lineId, ChangeLineStatusRequest request, Guid userId, CancellationToken ct = default);

    Task<PosTicketDto> GiftLineAsync(Guid businessId, Guid ticketId, Guid lineId, ChangeLineStatusRequest request, Guid userId, CancellationToken ct = default);

    /// <summary>İptal ya da ikram edilmiş kalemi geri alır (adisyon açıkken).</summary>
    Task<PosTicketDto> RestoreLineAsync(Guid businessId, Guid ticketId, Guid lineId, Guid userId, CancellationToken ct = default);

    Task<PosTicketDto> SetDiscountAsync(Guid businessId, Guid ticketId, SetDiscountRequest request, Guid userId, CancellationToken ct = default);

    Task<PosTicketDto> UpdateInfoAsync(Guid businessId, Guid ticketId, UpdateTicketInfoRequest request, Guid userId, CancellationToken ct = default);

    Task<PosTicketDto> MarkBillPrintedAsync(Guid businessId, Guid ticketId, Guid userId, CancellationToken ct = default);

    Task<PosTicketDto> MoveAsync(Guid businessId, Guid ticketId, MoveTicketRequest request, Guid userId, CancellationToken ct = default);

    /// <summary>Adisyonun tüm kalem ve ödemelerini hedef adisyona taşır; kaynak "birleştirildi" olur. Hedef döner.</summary>
    Task<PosTicketDto> MergeAsync(Guid businessId, Guid ticketId, MergeTicketRequest request, Guid userId, CancellationToken ct = default);

    /// <summary>Seçili kalemleri başka adisyona taşır; hedef adisyon döner.</summary>
    Task<PosTicketDto> SplitAsync(Guid businessId, Guid ticketId, SplitTicketRequest request, Guid userId, CancellationToken ct = default);

    Task<PosTicketDto> AddPaymentAsync(Guid businessId, Guid ticketId, AddPaymentRequest request, Guid userId, CancellationToken ct = default);

    Task<PosTicketDto> RemovePaymentAsync(Guid businessId, Guid ticketId, Guid paymentId, Guid userId, CancellationToken ct = default);

    /// <summary>Kalanı olmayan adisyonu kapatır: ödemesi tamam / tamamı ikram ise satış olarak, boşsa satışsız.</summary>
    Task<PosTicketDto> CloseAsync(Guid businessId, Guid ticketId, Guid userId, CancellationToken ct = default);
}

public class PosTicketService : IPosTicketService
{
    private const int MaxLineQuantity = 999;
    private const int MaxReasonLength = 200;
    private const decimal Tolerance = 0.005m;

    private readonly IUnitOfWork _unitOfWork;
    private readonly IPaymentTerminal _paymentTerminal;
    private readonly IPosSalesPoster _salesPoster;

    public PosTicketService(IUnitOfWork unitOfWork, IPaymentTerminal paymentTerminal, IPosSalesPoster salesPoster)
    {
        _unitOfWork = unitOfWork;
        _paymentTerminal = paymentTerminal;
        _salesPoster = salesPoster;
    }

    // ---------------------------------------------------------------- okuma

    public async Task<PosFloorDto> GetFloorAsync(Guid businessId, CancellationToken ct = default)
    {
        var period = await PosWorkPeriods.FindOpenAsync(_unitOfWork, businessId, ct);
        var areas = (await _unitOfWork.Repository<DiningArea>().ListAsync(a => a.BusinessId == businessId && a.IsActive, ct))
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Name).ToList();
        var tables = await _unitOfWork.Repository<DiningTable>().ListAsync(t => t.BusinessId == businessId && t.IsActive, ct);
        var open = await _unitOfWork.Repository<PosTicket>().ListAsync(t => t.BusinessId == businessId && t.Status == PosTicketStatus.Open, ct);
        var summaries = await SummarizeAsync(open, ct);
        var byTable = summaries.Where(s => s.TableId is not null).ToLookup(s => s.TableId!.Value);

        var floorAreas = areas
            .Select(area => new PosFloorAreaDto(
                area.Id,
                area.Name,
                tables.Where(t => t.AreaId == area.Id)
                    .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
                    .Select(t => new PosFloorTableDto(t.Id, t.Name, byTable[t.Id].OrderBy(x => x.Number).ToList()))
                    .ToList()))
            .ToList();

        var quick = summaries.Where(s => s.TableId is null).OrderBy(s => s.Number).ToList();
        return new PosFloorDto(period is null ? null : PosWorkPeriods.ToDto(period), floorAreas, quick);
    }

    public async Task<PosTicketDto> GetAsync(Guid businessId, Guid ticketId, CancellationToken ct = default)
        => await ToDtoAsync(await LoadAsync(businessId, ticketId, ct), ct);

    public async Task<List<PosTicketDto>> GetHistoryAsync(Guid businessId, DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var periods = await _unitOfWork.Repository<PosWorkPeriod>()
            .ListAsync(p => p.BusinessId == businessId && p.BusinessDate >= fromDate && p.BusinessDate <= toDate, ct);
        var periodIds = periods.Select(p => p.Id).ToList();
        if (periodIds.Count == 0)
        {
            return new List<PosTicketDto>();
        }

        var tickets = await _unitOfWork.Repository<PosTicket>().ListAsync(t =>
            periodIds.Contains(t.WorkPeriodId) && (t.Status == PosTicketStatus.Paid || t.Status == PosTicketStatus.Cancelled), ct);
        var ids = tickets.Select(t => t.Id).ToList();
        var lines = ids.Count == 0 ? new List<PosTicketLine>() : await _unitOfWork.Repository<PosTicketLine>().ListAsync(l => ids.Contains(l.TicketId), ct);
        var payments = ids.Count == 0 ? new List<PosTicketPayment>() : await _unitOfWork.Repository<PosTicketPayment>().ListAsync(p => ids.Contains(p.TicketId), ct);
        var linesByTicket = lines.ToLookup(l => l.TicketId);
        var paymentsByTicket = payments.ToLookup(p => p.TicketId);
        var lookups = await LoadLookupsAsync(businessId, ct);
        var periodsById = periods.ToDictionary(p => p.Id);

        return tickets
            .OrderByDescending(t => t.ClosedAtUtc ?? t.OpenedAtUtc)
            .Select(t => ToDto(new TicketAggregate(t, linesByTicket[t.Id].ToList(), paymentsByTicket[t.Id].ToList()), periodsById[t.WorkPeriodId].BusinessDate, lookups))
            .ToList();
    }

    // ---------------------------------------------------------------- açma ve kalemler

    public async Task<PosTicketDto> OpenAsync(Guid businessId, OpenTicketRequest request, Guid userId, CancellationToken ct = default)
    {
        await PosModule.EnsureEnabledAsync(_unitOfWork, businessId, ct);
        var period = await PosWorkPeriods.RequireOpenAsync(_unitOfWork, businessId, ct);
        if (request.TableId is not null)
        {
            await RequireActiveTableAsync(businessId, request.TableId.Value, ct);
        }

        var ticket = await CreateTicketAsync(businessId, period, request.TableId, ValidGuestCount(request.GuestCount), userId, ct);
        if (request.Lines is { Count: > 0 })
        {
            return await AddLinesAsync(businessId, ticket.Id, new AddTicketLinesRequest(request.Lines), userId, ct);
        }

        return await ToDtoAsync(new TicketAggregate(ticket, new List<PosTicketLine>(), new List<PosTicketPayment>()), ct);
    }

    public async Task<PosTicketDto> AddLinesAsync(Guid businessId, Guid ticketId, AddTicketLinesRequest request, Guid userId, CancellationToken ct = default)
    {
        if (request.Lines is null || request.Lines.Count == 0)
        {
            throw new ValidationAppException("Eklenecek ürün yok.");
        }

        var aggregate = await LoadOpenAsync(businessId, ticketId, ct);
        var sizeIds = request.Lines.Select(l => l.DishSizeId).Distinct().ToList();
        var sizes = (await _unitOfWork.Repository<DishSize>().ListAsync(s => s.BusinessId == businessId && sizeIds.Contains(s.Id), ct)).ToDictionary(s => s.Id);
        var dishIds = sizes.Values.Select(s => s.DishId).Distinct().ToList();
        var dishes = (await _unitOfWork.Repository<Dish>().ListAsync(d => dishIds.Contains(d.Id), ct)).ToDictionary(d => d.Id);
        var repo = _unitOfWork.Repository<PosTicketLine>();

        foreach (var item in request.Lines)
        {
            if (!sizes.TryGetValue(item.DishSizeId, out var size) || !size.IsActive
                || !dishes.TryGetValue(size.DishId, out var dish) || !dish.IsActive)
            {
                throw new ValidationAppException("Ürün bulunamadı ya da satışa kapalı. Ürün listesini yenileyin.");
            }

            if (item.Quantity < 1 || item.Quantity > MaxLineQuantity)
            {
                throw new ValidationAppException($"Adet 1–{MaxLineQuantity} arasında olmalı.");
            }

            var note = Trimmed(item.Note, MaxReasonLength);
            var same = aggregate.Lines.FirstOrDefault(l =>
                l.Status == PosLineStatus.Active && l.DishSizeId == size.Id && l.UnitPrice == size.SalePrice && l.Note == note);
            if (same is not null)
            {
                same.Quantity += item.Quantity;
                Touch(same, userId);
                repo.Update(same);
                continue;
            }

            var line = new PosTicketLine
            {
                BusinessId = businessId,
                TicketId = aggregate.Ticket.Id,
                DishSizeId = size.Id,
                ProductName = dish.Name,
                SizeName = size.Name,
                UnitPrice = size.SalePrice,
                Quantity = item.Quantity,
                Note = note,
                CreatedByUserId = userId
            };
            await repo.AddAsync(line, ct);
            aggregate.Lines.Add(line);
        }

        aggregate.Ticket.BillPrintedAtUtc = null; // hesap fişi verildikten sonra eklenen sipariş: fiş yeniden alınır
        await SaveTicketAsync(aggregate.Ticket, userId, ct);
        return await ToDtoAsync(aggregate, ct);
    }

    public Task<PosTicketDto> VoidLineAsync(Guid businessId, Guid ticketId, Guid lineId, ChangeLineStatusRequest request, Guid userId, CancellationToken ct = default)
        => ChangeLineStatusAsync(businessId, ticketId, lineId, PosLineStatus.Void, request, userId, ct);

    public Task<PosTicketDto> GiftLineAsync(Guid businessId, Guid ticketId, Guid lineId, ChangeLineStatusRequest request, Guid userId, CancellationToken ct = default)
        => ChangeLineStatusAsync(businessId, ticketId, lineId, PosLineStatus.Gift, request, userId, ct);

    private async Task<PosTicketDto> ChangeLineStatusAsync(Guid businessId, Guid ticketId, Guid lineId, PosLineStatus status,
        ChangeLineStatusRequest request, Guid userId, CancellationToken ct)
    {
        var aggregate = await LoadOpenAsync(businessId, ticketId, ct);
        var line = aggregate.Lines.FirstOrDefault(l => l.Id == lineId) ?? throw new NotFoundException(nameof(PosTicketLine), lineId);
        if (line.Status != PosLineStatus.Active)
        {
            throw new ConflictAppException("Bu kalem zaten iptal ya da ikram edilmiş.");
        }

        if (request.Quantity < 1 || request.Quantity > line.Quantity)
        {
            throw new ValidationAppException($"Adet 1–{line.Quantity} arasında olmalı.");
        }

        var reason = Trimmed(request.Reason, MaxReasonLength)
            ?? throw new ValidationAppException(status == PosLineStatus.Void ? "İptal nedeni girin." : "İkram nedeni girin.");
        var current = aggregate.Totals;
        EnsureCoversPaid(aggregate.Ticket, current.Subtotal - line.UnitPrice * request.Quantity, aggregate.Ticket.DiscountKind, aggregate.Ticket.DiscountValue, current.Paid);

        var target = await SplitOffAsync(aggregate, line, request.Quantity, ct);
        target.Status = status;
        target.StatusReason = reason;
        target.StatusChangedAtUtc = DateTime.UtcNow;
        target.StatusChangedByUserId = userId;
        Touch(target, userId);

        aggregate.Ticket.BillPrintedAtUtc = null;
        await SaveTicketAsync(aggregate.Ticket, userId, ct);
        return await ToDtoAsync(aggregate, ct);
    }

    public async Task<PosTicketDto> RestoreLineAsync(Guid businessId, Guid ticketId, Guid lineId, Guid userId, CancellationToken ct = default)
    {
        var aggregate = await LoadOpenAsync(businessId, ticketId, ct);
        var line = aggregate.Lines.FirstOrDefault(l => l.Id == lineId) ?? throw new NotFoundException(nameof(PosTicketLine), lineId);
        if (line.Status == PosLineStatus.Active)
        {
            return await ToDtoAsync(aggregate, ct);
        }

        line.Status = PosLineStatus.Active;
        line.StatusReason = null;
        line.StatusChangedAtUtc = DateTime.UtcNow;
        line.StatusChangedByUserId = userId;
        Touch(line, userId);
        _unitOfWork.Repository<PosTicketLine>().Update(line);

        aggregate.Ticket.BillPrintedAtUtc = null;
        await SaveTicketAsync(aggregate.Ticket, userId, ct);
        return await ToDtoAsync(aggregate, ct);
    }

    // ---------------------------------------------------------------- adisyon bilgileri

    public async Task<PosTicketDto> SetDiscountAsync(Guid businessId, Guid ticketId, SetDiscountRequest request, Guid userId, CancellationToken ct = default)
    {
        var aggregate = await LoadOpenAsync(businessId, ticketId, ct);
        var ticket = aggregate.Ticket;
        var (kind, value, reason) = request.Kind switch
        {
            PosDiscountKind.None => (PosDiscountKind.None, 0m, (string?)null),
            PosDiscountKind.Percent when request.Value is > 0 and <= 100 => (request.Kind, MoneyMath.Round(request.Value), Trimmed(request.Reason, MaxReasonLength)),
            PosDiscountKind.Amount when request.Value > 0 => (request.Kind, MoneyMath.Round(request.Value), Trimmed(request.Reason, MaxReasonLength)),
            _ => throw new ValidationAppException(request.Kind == PosDiscountKind.Percent
                ? "İndirim yüzdesi 0'dan büyük, en fazla 100 olmalı."
                : "İndirim tutarı 0'dan büyük olmalı.")
        };

        var current = aggregate.Totals;
        EnsureCoversPaid(ticket, current.Subtotal, kind, value, current.Paid);
        ticket.DiscountKind = kind;
        ticket.DiscountValue = value;
        ticket.DiscountReason = reason;
        ticket.BillPrintedAtUtc = null;
        await SaveTicketAsync(ticket, userId, ct);
        return await ToDtoAsync(aggregate, ct);
    }

    public async Task<PosTicketDto> UpdateInfoAsync(Guid businessId, Guid ticketId, UpdateTicketInfoRequest request, Guid userId, CancellationToken ct = default)
    {
        var aggregate = await LoadOpenAsync(businessId, ticketId, ct);
        aggregate.Ticket.GuestCount = ValidGuestCount(request.GuestCount);
        aggregate.Ticket.Note = Trimmed(request.Note, 300);
        await SaveTicketAsync(aggregate.Ticket, userId, ct);
        return await ToDtoAsync(aggregate, ct);
    }

    public async Task<PosTicketDto> MarkBillPrintedAsync(Guid businessId, Guid ticketId, Guid userId, CancellationToken ct = default)
    {
        var aggregate = await LoadOpenAsync(businessId, ticketId, ct);
        aggregate.Ticket.BillPrintedAtUtc = DateTime.UtcNow;
        await SaveTicketAsync(aggregate.Ticket, userId, ct);
        return await ToDtoAsync(aggregate, ct);
    }

    // ---------------------------------------------------------------- taşıma, birleştirme, bölme

    public async Task<PosTicketDto> MoveAsync(Guid businessId, Guid ticketId, MoveTicketRequest request, Guid userId, CancellationToken ct = default)
    {
        var aggregate = await LoadOpenAsync(businessId, ticketId, ct);
        await RequireActiveTableAsync(businessId, request.TableId, ct);
        aggregate.Ticket.TableId = request.TableId;
        await SaveTicketAsync(aggregate.Ticket, userId, ct);
        return await ToDtoAsync(aggregate, ct);
    }

    public async Task<PosTicketDto> MergeAsync(Guid businessId, Guid ticketId, MergeTicketRequest request, Guid userId, CancellationToken ct = default)
    {
        if (request.TargetTicketId == ticketId)
        {
            throw new ValidationAppException("Adisyon kendisiyle birleştirilemez.");
        }

        var source = await LoadOpenAsync(businessId, ticketId, ct);
        var target = await LoadOpenAsync(businessId, request.TargetTicketId, ct);
        if (source.Ticket.DiscountKind != PosDiscountKind.None)
        {
            throw new ConflictAppException("İndirimli adisyon birleştirilemez; önce indirimi kaldırın.");
        }

        var sourceTotals = source.Totals;
        var targetTotals = target.Totals;
        EnsureCoversPaid(target.Ticket, targetTotals.Subtotal + sourceTotals.Subtotal, target.Ticket.DiscountKind, target.Ticket.DiscountValue,
            targetTotals.Paid + sourceTotals.Paid);

        foreach (var line in source.Lines)
        {
            line.TicketId = target.Ticket.Id;
            Touch(line, userId);
            _unitOfWork.Repository<PosTicketLine>().Update(line);
            target.Lines.Add(line);
        }

        foreach (var payment in source.Payments)
        {
            payment.TicketId = target.Ticket.Id;
            payment.UpdatedAtUtc = DateTime.UtcNow;
            payment.UpdatedByUserId = userId;
            _unitOfWork.Repository<PosTicketPayment>().Update(payment);
            target.Payments.Add(payment);
        }

        source.Lines.Clear();
        source.Payments.Clear();
        MarkMerged(source.Ticket, target.Ticket.Id, userId);
        target.Ticket.BillPrintedAtUtc = null;
        _unitOfWork.Repository<PosTicket>().Update(source.Ticket);
        await SaveTicketAsync(target.Ticket, userId, ct);
        return await ToDtoAsync(target, ct);
    }

    public async Task<PosTicketDto> SplitAsync(Guid businessId, Guid ticketId, SplitTicketRequest request, Guid userId, CancellationToken ct = default)
    {
        if (request.Items is null || request.Items.Count == 0)
        {
            throw new ValidationAppException("Taşınacak kalem seçin.");
        }

        var source = await LoadOpenAsync(businessId, ticketId, ct);
        var moves = request.Items
            .GroupBy(i => i.LineId)
            .Select(g =>
            {
                var line = source.Lines.FirstOrDefault(l => l.Id == g.Key && l.Status == PosLineStatus.Active)
                    ?? throw new ValidationAppException("Yalnızca adisyondaki geçerli (iptal/ikram olmayan) kalemler taşınabilir.");
                var quantity = g.Sum(i => i.Quantity);
                if (quantity < 1 || quantity > line.Quantity)
                {
                    throw new ValidationAppException($"{line.ProductName}: adet 1–{line.Quantity} arasında olmalı.");
                }

                return (line, quantity);
            })
            .ToList();

        // Taşımadan önce: kaynakta kalan tutar alınmış ödemenin altına düşmemeli.
        var movedAmount = moves.Sum(m => m.line.UnitPrice * m.quantity);
        var current = source.Totals;
        EnsureCoversPaid(source.Ticket, current.Subtotal - movedAmount, source.Ticket.DiscountKind, source.Ticket.DiscountValue, current.Paid);

        TicketAggregate target;
        if (request.TargetTicketId is not null)
        {
            if (request.TargetTicketId == ticketId)
            {
                throw new ValidationAppException("Hedef adisyon kaynakla aynı olamaz.");
            }

            target = await LoadOpenAsync(businessId, request.TargetTicketId.Value, ct);
        }
        else
        {
            var tableId = request.TargetTableId ?? source.Ticket.TableId;
            if (tableId is not null)
            {
                await RequireActiveTableAsync(businessId, tableId.Value, ct);
            }

            var period = await PosWorkPeriods.RequireOpenAsync(_unitOfWork, businessId, ct);
            var ticket = await CreateTicketAsync(businessId, period, tableId, null, userId, ct);
            target = new TicketAggregate(ticket, new List<PosTicketLine>(), new List<PosTicketPayment>());
        }

        var repo = _unitOfWork.Repository<PosTicketLine>();
        foreach (var (line, quantity) in moves)
        {
            var moved = await SplitOffAsync(source, line, quantity, ct);
            moved.TicketId = target.Ticket.Id;
            Touch(moved, userId);
            repo.Update(moved);
            source.Lines.Remove(moved);
            target.Lines.Add(moved);
        }

        source.Ticket.BillPrintedAtUtc = null;
        target.Ticket.BillPrintedAtUtc = null;
        var nothingLeft = !source.Lines.Any(l => l.Status != PosLineStatus.Void) && source.Payments.Count == 0;
        if (nothingLeft)
        {
            MarkMerged(source.Ticket, target.Ticket.Id, userId);
        }

        _unitOfWork.Repository<PosTicket>().Update(source.Ticket);
        await SaveTicketAsync(target.Ticket, userId, ct);
        return await ToDtoAsync(target, ct);
    }

    // ---------------------------------------------------------------- ödeme ve kapanış

    public async Task<PosTicketDto> AddPaymentAsync(Guid businessId, Guid ticketId, AddPaymentRequest request, Guid userId, CancellationToken ct = default)
    {
        if (request.Method is not (PaymentMethod.Cash or PaymentMethod.Card))
        {
            throw new ValidationAppException("Ödeme nakit ya da kart olmalı.");
        }

        var aggregate = await LoadOpenAsync(businessId, ticketId, ct);
        var amount = MoneyMath.Round(request.Amount);
        var remaining = aggregate.Totals.Remaining;
        if (amount <= 0)
        {
            throw new ValidationAppException("Ödeme tutarı 0'dan büyük olmalı.");
        }

        if (amount > remaining + Tolerance)
        {
            throw new ValidationAppException($"Ödeme kalan tutarı ({MoneyText.Format(remaining)}) aşamaz. Nakitte para üstü kasada hesaplanır.");
        }

        string? reference = null;
        if (request.Method == PaymentMethod.Card && request.SendToTerminal)
        {
            var result = await _paymentTerminal.ChargeAsync(new TerminalChargeRequest(businessId, ticketId, aggregate.Ticket.Number, amount), ct);
            if (!result.Approved)
            {
                throw new ConflictAppException(result.Message ?? "POS cihazı ödemeyi onaylamadı.");
            }

            reference = result.Reference;
        }

        var payment = new PosTicketPayment
        {
            BusinessId = businessId,
            TicketId = aggregate.Ticket.Id,
            Method = request.Method,
            Amount = amount,
            TerminalReference = reference,
            CreatedByUserId = userId
        };
        await _unitOfWork.Repository<PosTicketPayment>().AddAsync(payment, ct);
        aggregate.Payments.Add(payment);

        if (aggregate.Totals.Remaining <= Tolerance)
        {
            await CloseAndPostAsync(aggregate, userId, ct);
        }
        else
        {
            await SaveTicketAsync(aggregate.Ticket, userId, ct);
        }

        return await ToDtoAsync(aggregate, ct);
    }

    public async Task<PosTicketDto> RemovePaymentAsync(Guid businessId, Guid ticketId, Guid paymentId, Guid userId, CancellationToken ct = default)
    {
        var aggregate = await LoadOpenAsync(businessId, ticketId, ct);
        var payment = aggregate.Payments.FirstOrDefault(p => p.Id == paymentId) ?? throw new NotFoundException(nameof(PosTicketPayment), paymentId);
        _unitOfWork.Repository<PosTicketPayment>().Remove(payment);
        aggregate.Payments.Remove(payment);
        await SaveTicketAsync(aggregate.Ticket, userId, ct);
        return await ToDtoAsync(aggregate, ct);
    }

    public async Task<PosTicketDto> CloseAsync(Guid businessId, Guid ticketId, Guid userId, CancellationToken ct = default)
    {
        var aggregate = await LoadOpenAsync(businessId, ticketId, ct);
        var totals = aggregate.Totals;
        if (totals.Remaining > Tolerance)
        {
            throw new ConflictAppException($"Kalan {MoneyText.Format(totals.Remaining)} ödenmeden adisyon kapatılamaz.");
        }

        var hasSale = aggregate.Lines.Any(l => l.Status != PosLineStatus.Void);
        if (hasSale || aggregate.Payments.Count > 0)
        {
            await CloseAndPostAsync(aggregate, userId, ct);
        }
        else
        {
            aggregate.Ticket.Status = PosTicketStatus.Cancelled;
            aggregate.Ticket.ClosedAtUtc = DateTime.UtcNow;
            aggregate.Ticket.ClosedByUserId = userId;
            await SaveTicketAsync(aggregate.Ticket, userId, ct);
        }

        return await ToDtoAsync(aggregate, ct);
    }

    private async Task CloseAndPostAsync(TicketAggregate aggregate, Guid userId, CancellationToken ct)
    {
        var ticket = aggregate.Ticket;
        ticket.Status = PosTicketStatus.Paid;
        ticket.ClosedAtUtc = DateTime.UtcNow;
        ticket.ClosedByUserId = userId;
        await SaveTicketAsync(ticket, userId, ct);

        var period = await _unitOfWork.Repository<PosWorkPeriod>().GetByIdAsync(ticket.WorkPeriodId, ct)
            ?? throw new NotFoundException(nameof(PosWorkPeriod), ticket.WorkPeriodId);
        await _salesPoster.PostAsync(ticket, aggregate.Lines, aggregate.Payments, period.BusinessDate, userId, ct);
    }

    // ---------------------------------------------------------------- yardımcılar

    private sealed class TicketAggregate(PosTicket ticket, List<PosTicketLine> lines, List<PosTicketPayment> payments)
    {
        public PosTicket Ticket { get; } = ticket;
        public List<PosTicketLine> Lines { get; } = lines;
        public List<PosTicketPayment> Payments { get; } = payments;
        public PosTicketTotals Totals => PosTicketTotals.Calculate(Ticket, Lines, Payments);
    }

    private sealed record Lookups(Dictionary<Guid, DiningTable> Tables, Dictionary<Guid, DiningArea> Areas);

    private async Task<TicketAggregate> LoadAsync(Guid businessId, Guid ticketId, CancellationToken ct)
    {
        var ticket = await _unitOfWork.Repository<PosTicket>().GetByIdAsync(ticketId, ct);
        if (ticket is null || ticket.BusinessId != businessId)
        {
            throw new NotFoundException(nameof(PosTicket), ticketId);
        }

        var lines = await _unitOfWork.Repository<PosTicketLine>().ListAsync(l => l.TicketId == ticketId, ct);
        var payments = await _unitOfWork.Repository<PosTicketPayment>().ListAsync(p => p.TicketId == ticketId, ct);
        return new TicketAggregate(ticket, lines, payments);
    }

    private async Task<TicketAggregate> LoadOpenAsync(Guid businessId, Guid ticketId, CancellationToken ct)
    {
        await PosModule.EnsureEnabledAsync(_unitOfWork, businessId, ct);
        await _unitOfWork.Repository<PosTicket>().LockAsync(ticketId, ct); // kasa ve çalışanlar aynı adisyonda çalışabilir
        var aggregate = await LoadAsync(businessId, ticketId, ct);
        if (aggregate.Ticket.Status != PosTicketStatus.Open)
        {
            throw new ConflictAppException($"Adisyon #{aggregate.Ticket.Number} kapanmış; değiştirilemez. Masa ekranını yenileyin.");
        }

        return aggregate;
    }

    private async Task<PosTicket> CreateTicketAsync(Guid businessId, PosWorkPeriod period, Guid? tableId, int? guestCount, Guid userId, CancellationToken ct)
    {
        var settings = await PosModule.GetOrCreateSettingsAsync(_unitOfWork, businessId, ct);
        await _unitOfWork.Repository<PosSettings>().LockAsync(settings.Id, ct); // iki cihaz aynı adisyon numarasını almasın
        settings.LastTicketNumber += 1;
        settings.UpdatedAtUtc = DateTime.UtcNow;
        _unitOfWork.Repository<PosSettings>().Update(settings);

        var ticket = new PosTicket
        {
            BusinessId = businessId,
            Number = settings.LastTicketNumber,
            WorkPeriodId = period.Id,
            TableId = tableId,
            GuestCount = guestCount,
            Status = PosTicketStatus.Open,
            OpenedAtUtc = DateTime.UtcNow,
            CreatedByUserId = userId
        };
        await _unitOfWork.Repository<PosTicket>().AddAsync(ticket, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        return ticket;
    }

    /// <summary>Kalemin verilen adedini ayrı bir kaleme böler (adet tamamsa kalemin kendisi döner).</summary>
    private async Task<PosTicketLine> SplitOffAsync(TicketAggregate aggregate, PosTicketLine line, int quantity, CancellationToken ct)
    {
        var repo = _unitOfWork.Repository<PosTicketLine>();
        if (quantity == line.Quantity)
        {
            repo.Update(line);
            return line;
        }

        line.Quantity -= quantity;
        repo.Update(line);
        var part = new PosTicketLine
        {
            BusinessId = line.BusinessId,
            TicketId = line.TicketId,
            DishSizeId = line.DishSizeId,
            ProductName = line.ProductName,
            SizeName = line.SizeName,
            UnitPrice = line.UnitPrice,
            Quantity = quantity,
            Note = line.Note,
            Status = line.Status,
            CreatedAtUtc = line.CreatedAtUtc,
            CreatedByUserId = line.CreatedByUserId
        };
        await repo.AddAsync(part, ct);
        aggregate.Lines.Add(part);
        return part;
    }

    /// <summary>
    /// Değişiklik uygulanmadan önce: yeni ara toplam ve indirimle adisyon toplamı alınmış ödemenin altına düşmemeli
    /// (önce doğrula, sonra değiştir — yarım kalan değişiklik olmaz).
    /// </summary>
    private static void EnsureCoversPaid(PosTicket ticket, decimal subtotal, PosDiscountKind discountKind, decimal discountValue, decimal paid)
    {
        var total = subtotal - PosTicketTotals.DiscountOf(discountKind, discountValue, subtotal);
        if (total + Tolerance < paid)
        {
            throw new ConflictAppException(
                $"Bu işlem adisyon #{ticket.Number} toplamını alınan ödemenin ({MoneyText.Format(paid)}) altına düşürür. Önce ödemeyi geri alın.");
        }
    }

    private static void MarkMerged(PosTicket ticket, Guid targetId, Guid userId)
    {
        ticket.Status = PosTicketStatus.Merged;
        ticket.MergedIntoTicketId = targetId;
        ticket.ClosedAtUtc = DateTime.UtcNow;
        ticket.ClosedByUserId = userId;
        ticket.UpdatedAtUtc = DateTime.UtcNow;
        ticket.UpdatedByUserId = userId;
    }

    private async Task SaveTicketAsync(PosTicket ticket, Guid userId, CancellationToken ct)
    {
        ticket.UpdatedAtUtc = DateTime.UtcNow;
        ticket.UpdatedByUserId = userId;
        _unitOfWork.Repository<PosTicket>().Update(ticket);
        await _unitOfWork.SaveChangesAsync(ct);
    }

    private static void Touch(PosTicketLine line, Guid userId)
    {
        line.UpdatedAtUtc = DateTime.UtcNow;
        line.UpdatedByUserId = userId;
    }

    private async Task RequireActiveTableAsync(Guid businessId, Guid tableId, CancellationToken ct)
    {
        var table = await _unitOfWork.Repository<DiningTable>().GetByIdAsync(tableId, ct);
        if (table is null || table.BusinessId != businessId || !table.IsActive)
        {
            throw new ValidationAppException("Masa bulunamadı ya da pasif.");
        }
    }

    private static int? ValidGuestCount(int? guestCount) => guestCount switch
    {
        null or 0 => null,
        < 0 or > 99 => throw new ValidationAppException("Kişi sayısı 1–99 arasında olmalı."),
        _ => guestCount
    };

    private static string? Trimmed(string? value, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length <= maxLength ? trimmed : throw new ValidationAppException($"Metin en fazla {maxLength} karakter olabilir.");
    }

    private async Task<List<PosTicketSummaryDto>> SummarizeAsync(List<PosTicket> tickets, CancellationToken ct)
    {
        var ids = tickets.Select(t => t.Id).ToList();
        if (ids.Count == 0)
        {
            return new List<PosTicketSummaryDto>();
        }

        var lines = (await _unitOfWork.Repository<PosTicketLine>().ListAsync(l => ids.Contains(l.TicketId), ct)).ToLookup(l => l.TicketId);
        var payments = (await _unitOfWork.Repository<PosTicketPayment>().ListAsync(p => ids.Contains(p.TicketId), ct)).ToLookup(p => p.TicketId);
        return tickets.Select(t =>
        {
            var ticketLines = lines[t.Id].ToList();
            var totals = PosTicketTotals.Calculate(t, ticketLines, payments[t.Id].ToList());
            var itemCount = ticketLines.Where(l => l.Status != PosLineStatus.Void).Sum(l => l.Quantity);
            return new PosTicketSummaryDto(t.Id, t.Number, t.TableId, totals.Total, totals.Remaining, itemCount, t.OpenedAtUtc,
                t.BillPrintedAtUtc is not null, t.GuestCount);
        }).ToList();
    }

    private async Task<Lookups> LoadLookupsAsync(Guid businessId, CancellationToken ct)
    {
        var tables = (await _unitOfWork.Repository<DiningTable>().ListAsync(t => t.BusinessId == businessId, ct)).ToDictionary(t => t.Id);
        var areas = (await _unitOfWork.Repository<DiningArea>().ListAsync(a => a.BusinessId == businessId, ct)).ToDictionary(a => a.Id);
        return new Lookups(tables, areas);
    }

    private async Task<PosTicketDto> ToDtoAsync(TicketAggregate aggregate, CancellationToken ct)
    {
        var period = await _unitOfWork.Repository<PosWorkPeriod>().GetByIdAsync(aggregate.Ticket.WorkPeriodId, ct);
        var lookups = await LoadLookupsAsync(aggregate.Ticket.BusinessId, ct);
        return ToDto(aggregate, period?.BusinessDate ?? BusinessClock.Today, lookups);
    }

    private static PosTicketDto ToDto(TicketAggregate aggregate, DateOnly businessDate, Lookups lookups)
    {
        var ticket = aggregate.Ticket;
        var totals = aggregate.Totals;
        DiningTable? table = ticket.TableId is { } tableId ? lookups.Tables.GetValueOrDefault(tableId) : null;
        DiningArea? area = table is null ? null : lookups.Areas.GetValueOrDefault(table.AreaId);

        return new PosTicketDto(
            ticket.Id, ticket.Number, ticket.Status, ticket.TableId, table?.Name, area?.Name, ticket.GuestCount, ticket.Note,
            ticket.DiscountKind, ticket.DiscountValue, ticket.DiscountReason,
            totals.Subtotal, totals.GiftTotal, totals.DiscountAmount, totals.Total, totals.Paid, Math.Max(0, totals.Remaining),
            businessDate, ticket.OpenedAtUtc, ticket.ClosedAtUtc, ticket.BillPrintedAtUtc, ticket.MergedIntoTicketId,
            aggregate.Lines
                .OrderBy(l => l.CreatedAtUtc).ThenBy(l => l.Status)
                .Select(l => new PosTicketLineDto(l.Id, l.DishSizeId, l.ProductName, l.SizeName, l.UnitPrice, l.Quantity, l.Amount,
                    l.Note, l.Status, l.StatusReason, l.CreatedAtUtc, l.StatusChangedAtUtc))
                .ToList(),
            aggregate.Payments
                .OrderBy(p => p.CreatedAtUtc)
                .Select(p => new PosTicketPaymentDto(p.Id, p.Method, p.Amount, p.TerminalReference, p.CreatedAtUtc))
                .ToList());
    }
}
