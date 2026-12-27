using TaneHesap.Application.Common;
using TaneHesap.Application.Common.Exceptions;
using TaneHesap.Application.Common.Interfaces;
using TaneHesap.Domain.Entities;
using TaneHesap.Domain.Enums;

namespace TaneHesap.Application.Pos;

/// <summary>
/// Gün başı / gün sonu. Gün başlatılmadan adisyon açılmaz; gün sonu yalnızca açık adisyon kalmadıysa yapılır.
/// bkz. Proje Raporu bölüm 3.17.
/// </summary>
public interface IPosWorkPeriodService
{
    Task<PosStatusDto> GetStatusAsync(Guid businessId, CancellationToken ct = default);

    Task<PosWorkPeriodDto> StartAsync(Guid businessId, Guid userId, CancellationToken ct = default);

    Task<PosWorkPeriodDto> EndAsync(Guid businessId, Guid userId, CancellationToken ct = default);

    /// <summary>Bir iş gününün kasa özeti (o güne ait tüm dönemlerin adisyonları).</summary>
    Task<PosDaySummaryDto> GetDaySummaryAsync(Guid businessId, DateOnly date, CancellationToken ct = default);
}

public static class PosWorkPeriods
{
    public static async Task<PosWorkPeriod?> FindOpenAsync(IUnitOfWork unitOfWork, Guid businessId, CancellationToken ct)
        => (await unitOfWork.Repository<PosWorkPeriod>().ListAsync(p => p.BusinessId == businessId && p.EndedAtUtc == null, ct))
            .OrderByDescending(p => p.StartedAtUtc)
            .FirstOrDefault();

    /// <summary>
    /// Açık günü kilitleyerek döner (yazan işlemler için): gün sonu ile yeni adisyon aynı anda gelirse kapanmış güne
    /// adisyon açılmaz.
    /// </summary>
    public static async Task<PosWorkPeriod> RequireOpenAsync(IUnitOfWork unitOfWork, Guid businessId, CancellationToken ct)
    {
        var period = await FindOpenAsync(unitOfWork, businessId, ct);
        if (period is not null)
        {
            await unitOfWork.Repository<PosWorkPeriod>().LockAsync(period.Id, ct);
        }

        return period is { EndedAtUtc: null }
            ? period
            : throw new ConflictAppException("Gün başlatılmadı. Satışa başlamak için kasada \"Günü başlat\"a basın.");
    }

    public static PosWorkPeriodDto ToDto(PosWorkPeriod period) => new(period.Id, period.BusinessDate, period.StartedAtUtc, period.EndedAtUtc);
}

public class PosWorkPeriodService : IPosWorkPeriodService
{
    private readonly IUnitOfWork _unitOfWork;

    public PosWorkPeriodService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<PosStatusDto> GetStatusAsync(Guid businessId, CancellationToken ct = default)
    {
        var isEnabled = await PosModule.IsEnabledAsync(_unitOfWork, businessId, ct);
        var open = await PosWorkPeriods.FindOpenAsync(_unitOfWork, businessId, ct);
        return new PosStatusDto(isEnabled, open is null ? null : PosWorkPeriods.ToDto(open), BusinessClock.Today);
    }

    public async Task<PosWorkPeriodDto> StartAsync(Guid businessId, Guid userId, CancellationToken ct = default)
    {
        await PosModule.EnsureEnabledAsync(_unitOfWork, businessId, ct);
        if (await PosWorkPeriods.FindOpenAsync(_unitOfWork, businessId, ct) is not null)
        {
            throw new ConflictAppException("Gün zaten başlatılmış.");
        }

        var period = new PosWorkPeriod
        {
            BusinessId = businessId,
            BusinessDate = BusinessClock.Today,
            StartedAtUtc = DateTime.UtcNow,
            StartedByUserId = userId,
            CreatedByUserId = userId
        };
        await _unitOfWork.Repository<PosWorkPeriod>().AddAsync(period, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        return PosWorkPeriods.ToDto(period);
    }

    public async Task<PosWorkPeriodDto> EndAsync(Guid businessId, Guid userId, CancellationToken ct = default)
    {
        var period = await PosWorkPeriods.RequireOpenAsync(_unitOfWork, businessId, ct);
        var openTickets = await _unitOfWork.Repository<PosTicket>()
            .ListAsync(t => t.WorkPeriodId == period.Id && t.Status == PosTicketStatus.Open, ct);
        if (openTickets.Count > 0)
        {
            var numbers = string.Join(", ", openTickets.OrderBy(t => t.Number).Take(8).Select(t => $"#{t.Number}"));
            throw new ConflictAppException($"{openTickets.Count} açık adisyon var ({numbers}). Gün sonu için önce hepsini kapatın.");
        }

        period.EndedAtUtc = DateTime.UtcNow;
        period.EndedByUserId = userId;
        period.UpdatedAtUtc = DateTime.UtcNow;
        period.UpdatedByUserId = userId;
        _unitOfWork.Repository<PosWorkPeriod>().Update(period);
        await _unitOfWork.SaveChangesAsync(ct);
        return PosWorkPeriods.ToDto(period);
    }

    public async Task<PosDaySummaryDto> GetDaySummaryAsync(Guid businessId, DateOnly date, CancellationToken ct = default)
    {
        var periods = await _unitOfWork.Repository<PosWorkPeriod>().ListAsync(p => p.BusinessId == businessId && p.BusinessDate == date, ct);
        var periodIds = periods.Select(p => p.Id).ToList();
        var tickets = periodIds.Count == 0
            ? new List<PosTicket>()
            : await _unitOfWork.Repository<PosTicket>().ListAsync(t => periodIds.Contains(t.WorkPeriodId), ct);
        var ticketIds = tickets.Select(t => t.Id).ToList();
        var lines = ticketIds.Count == 0
            ? new List<PosTicketLine>()
            : await _unitOfWork.Repository<PosTicketLine>().ListAsync(l => ticketIds.Contains(l.TicketId), ct);
        var payments = ticketIds.Count == 0
            ? new List<PosTicketPayment>()
            : await _unitOfWork.Repository<PosTicketPayment>().ListAsync(p => ticketIds.Contains(p.TicketId), ct);

        var linesByTicket = lines.ToLookup(l => l.TicketId);
        var paymentsByTicket = payments.ToLookup(p => p.TicketId);
        var totals = tickets.ToDictionary(t => t.Id, t => PosTicketTotals.Calculate(t, linesByTicket[t.Id].ToList(), paymentsByTicket[t.Id].ToList()));

        var closed = tickets.Where(t => t.Status == PosTicketStatus.Paid).ToList();
        var open = tickets.Where(t => t.Status == PosTicketStatus.Open).ToList();
        var closedPayments = closed.SelectMany(t => paymentsByTicket[t.Id]).ToList();
        var cash = closedPayments.Where(p => p.Method == PaymentMethod.Cash).Sum(p => p.Amount);
        var card = closedPayments.Where(p => p.Method == PaymentMethod.Card).Sum(p => p.Amount);

        return new PosDaySummaryDto(
            date,
            periods.Any(p => p.IsOpen),
            open.Count,
            open.Sum(t => totals[t.Id].Total),
            closed.Count,
            cash,
            card,
            cash + card,
            closed.Sum(t => totals[t.Id].DiscountAmount),
            closed.Sum(t => totals[t.Id].GiftTotal),
            tickets.Sum(t => totals[t.Id].VoidTotal),
            closed.Sum(t => t.GuestCount ?? 0));
    }
}
