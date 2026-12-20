using TaneHesap.Application.Common;
using TaneHesap.Domain.Entities;
using TaneHesap.Domain.Enums;

namespace TaneHesap.Application.Pos;

/// <summary>
/// Adisyonun tutarları — tek kural, her yerde (ekran, ödeme, kapanış, gün özeti) bu kullanılır:
/// ara toplam = aktif kalemler; ikram ve iptal ara toplama girmez; indirim ara toplamdan düşer;
/// kalan = toplam − ödenen.
/// </summary>
public readonly record struct PosTicketTotals(
    decimal Subtotal, decimal GiftTotal, decimal VoidTotal, decimal DiscountAmount, decimal Total, decimal Paid)
{
    public decimal Remaining => Total - Paid;

    public bool IsFullyPaid => Total > 0 ? Paid >= Total : true;

    public static PosTicketTotals Calculate(PosTicket ticket, IReadOnlyCollection<PosTicketLine> lines, IReadOnlyCollection<PosTicketPayment> payments)
    {
        var subtotal = MoneyMath.Round(lines.Where(l => l.Status == PosLineStatus.Active).Sum(l => l.Amount));
        var gift = MoneyMath.Round(lines.Where(l => l.Status == PosLineStatus.Gift).Sum(l => l.Amount));
        var voided = MoneyMath.Round(lines.Where(l => l.Status == PosLineStatus.Void).Sum(l => l.Amount));
        var discount = DiscountOf(ticket.DiscountKind, ticket.DiscountValue, subtotal);
        var paid = MoneyMath.Round(payments.Sum(p => p.Amount));
        return new PosTicketTotals(subtotal, gift, voided, discount, subtotal - discount, paid);
    }

    /// <summary>İndirim tutarı ara toplamı geçemez.</summary>
    public static decimal DiscountOf(PosDiscountKind kind, decimal value, decimal subtotal) => kind switch
    {
        PosDiscountKind.Percent => Math.Min(subtotal, MoneyMath.Round(subtotal * value / 100m)),
        PosDiscountKind.Amount => Math.Min(subtotal, MoneyMath.Round(value)),
        _ => 0m
    };
}
