using TaneHesap.Application.Common;
using TaneHesap.Domain.Enums;

namespace TaneHesap.Application.Pos;

/// <summary>Kapanan adisyonun bir kalemi: brüt tutar (birim fiyat × adet); ikramda tutar ciroya girmez.</summary>
public record PosSaleLine(Guid DishSizeId, string ProductName, int Quantity, decimal GrossAmount, bool IsGift);

/// <summary>Gün sonu kayıtlarına yazılacak satış satırı.</summary>
public record PosSaleRow(Guid DishSizeId, string ProductName, int Quantity, decimal Amount, PaymentMethod Method);

/// <summary>
/// Kapanan adisyonu satış satırlarına çevirir (saf fonksiyon). İki kural:
/// (1) indirim kalemlere brüt tutarları oranında dağıtılır (yuvarlama farkı son kaleme);
/// (2) satış satırının tek ödeme şekli olduğu için net tutarlar ödemelere (önce nakit, sonra kart) sırayla
/// dağıtılır; iki ödemeye bölünen kalemin ikinci parçası 0 adetle yazılır — böylece stok düşümü adet kadar,
/// nakit kasasına ve bankaya yazılan tutar ödemelerin kendisi kadar olur.
/// İkram kalemleri 0 tutarla yazılır (stoktan düşer, ciroya girmez).
/// </summary>
public static class PosSalesAllocator
{
    private static readonly PaymentMethod[] MethodOrder = { PaymentMethod.Cash, PaymentMethod.Card };

    public static List<PosSaleRow> Allocate(IReadOnlyList<PosSaleLine> lines, decimal discount, IReadOnlyDictionary<PaymentMethod, decimal> payments)
    {
        var rows = new List<PosSaleRow>();
        var sold = lines.Where(l => !l.IsGift).ToList();
        var nets = DistributeDiscount(sold.Select(l => l.GrossAmount).ToList(), discount);

        var buckets = MethodOrder
            .Select(m => new Bucket(m, MoneyMath.Round(payments.GetValueOrDefault(m))))
            .Where(b => b.Remaining > 0)
            .ToList();
        var defaultMethod = buckets.FirstOrDefault()?.Method ?? PaymentMethod.Cash;

        for (var i = 0; i < sold.Count; i++)
        {
            var line = sold[i];
            var remaining = nets[i];
            if (remaining <= 0)
            {
                rows.Add(new PosSaleRow(line.DishSizeId, line.ProductName, line.Quantity, 0m, defaultMethod));
                continue;
            }

            var quantity = line.Quantity;
            while (remaining > 0)
            {
                var bucket = buckets.FirstOrDefault(b => b.Remaining > 0);
                if (bucket is null)
                {
                    // Ödemeler toplamı yetmiyorsa (olmamalı) kalan son ödeme şekline yazılır; tutar kaybolmaz.
                    rows.Add(new PosSaleRow(line.DishSizeId, line.ProductName, quantity, remaining, buckets.LastOrDefault()?.Method ?? defaultMethod));
                    break;
                }

                var part = Math.Min(remaining, bucket.Remaining);
                rows.Add(new PosSaleRow(line.DishSizeId, line.ProductName, quantity, part, bucket.Method));
                bucket.Remaining -= part;
                remaining -= part;
                quantity = 0;
            }
        }

        rows.AddRange(lines.Where(l => l.IsGift).Select(l => new PosSaleRow(l.DishSizeId, l.ProductName, l.Quantity, 0m, defaultMethod)));
        return rows;
    }

    /// <summary>İndirimi brüt tutarlar oranında dağıtır; toplam her zaman (brüt toplam − indirim) olur.</summary>
    public static List<decimal> DistributeDiscount(IReadOnlyList<decimal> grossAmounts, decimal discount)
    {
        var gross = grossAmounts.Sum();
        if (discount <= 0 || gross <= 0)
        {
            return grossAmounts.ToList();
        }

        discount = Math.Min(discount, gross);
        var nets = new List<decimal>(grossAmounts.Count);
        var distributed = 0m;
        var lastPricedIndex = grossAmounts.Select((amount, index) => (amount, index)).Last(x => x.amount > 0).index;

        for (var i = 0; i < grossAmounts.Count; i++)
        {
            var share = i == lastPricedIndex
                ? discount - distributed
                : MoneyMath.Round(discount * grossAmounts[i] / gross);
            distributed += i == lastPricedIndex ? 0 : share;
            nets.Add(Math.Max(0, grossAmounts[i] - share));
        }

        return nets;
    }

    private sealed class Bucket(PaymentMethod method, decimal remaining)
    {
        public PaymentMethod Method { get; } = method;
        public decimal Remaining { get; set; } = remaining;
    }
}
