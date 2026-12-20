using TaneHesap.Application.Common;
using TaneHesap.Application.Common.Interfaces;
using TaneHesap.Application.DailySales;
using TaneHesap.Domain.Entities;
using TaneHesap.Domain.Enums;

namespace TaneHesap.Application.Pos;

/// <summary>
/// Kapanan adisyonu gün sonu kayıtlarına işler: satış satırları (dükkân içi, adisyonun iş günü) yazılır, sonra
/// o günün türetilmiş kayıtları (reçeteye göre stok düşümü, nakit kasası/banka geliri, POS komisyonu) Excel
/// yüklemesiyle aynı kurallarla yeniden hesaplanır (<see cref="IDailySalesSideEffect"/>). Böylece raporlar, stok,
/// kasa ve gelir doğrulama kasa satışlarını Excel satışlarından farksız görür.
/// </summary>
public interface IPosSalesPoster
{
    Task PostAsync(PosTicket ticket, IReadOnlyCollection<PosTicketLine> lines, IReadOnlyCollection<PosTicketPayment> payments,
        DateOnly businessDate, Guid userId, CancellationToken ct = default);
}

public class PosSalesPoster : IPosSalesPoster
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IReadOnlyList<IDailySalesSideEffect> _sideEffects;

    public PosSalesPoster(IUnitOfWork unitOfWork, IEnumerable<IDailySalesSideEffect> sideEffects)
    {
        _unitOfWork = unitOfWork;
        _sideEffects = sideEffects.ToList();
    }

    public async Task PostAsync(PosTicket ticket, IReadOnlyCollection<PosTicketLine> lines, IReadOnlyCollection<PosTicketPayment> payments,
        DateOnly businessDate, Guid userId, CancellationToken ct = default)
    {
        var totals = PosTicketTotals.Calculate(ticket, lines, payments);
        var saleLines = lines
            .Where(l => l.Status != PosLineStatus.Void)
            .OrderBy(l => l.CreatedAtUtc)
            .Select(l => new PosSaleLine(l.DishSizeId, $"{l.ProductName} ({l.SizeName})", l.Quantity, l.Amount, l.Status == PosLineStatus.Gift))
            .ToList();
        var paidByMethod = payments.GroupBy(p => p.Method).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));
        var rows = PosSalesAllocator.Allocate(saleLines, totals.DiscountAmount, paidByMethod);

        var saleTime = TimeOnly.FromDateTime(BusinessClock.Now);
        var orderNumber = $"Adisyon {ticket.Number}";
        var repo = _unitOfWork.Repository<DailySalesEntry>();
        foreach (var row in rows)
        {
            await repo.AddAsync(new DailySalesEntry
            {
                BusinessId = ticket.BusinessId,
                SaleDate = businessDate,
                SaleTime = saleTime,
                DishSizeId = row.DishSizeId,
                ProductName = row.ProductName,
                ExternalOrderNumber = orderNumber,
                Quantity = row.Quantity,
                TotalAmount = row.Amount,
                PaymentMethod = row.Method,
                Channel = SalesChannel.InStore,
                PosTicketId = ticket.Id,
                CreatedByUserId = userId
            }, ct);
        }

        await _unitOfWork.SaveChangesAsync(ct);

        var dates = new[] { businessDate };
        foreach (var sideEffect in _sideEffects)
        {
            await sideEffect.ApplyAsync(ticket.BusinessId, dates, userId, ct);
        }
    }
}
