using TaneHesap.Domain.Common;
using TaneHesap.Domain.Enums;

namespace TaneHesap.Domain.Entities;

/// <summary>
/// İşletmenin kasa (adisyon) modülü ayarları — işletme başına tek satır. Modül açıksa dükkân içi satışlar
/// kasadan anlık gelir; Gün Sonu'ndaki Kasa Excel yüklemesi kapanır. bkz. Proje Raporu bölüm 3.17.
/// </summary>
public class PosSettings : BaseEntity, ITenantEntity
{
    public Guid BusinessId { get; set; }
    public Business? Business { get; set; }

    public bool IsEnabled { get; set; }

    /// <summary>Son verilen adisyon numarası (işletme genelinde artar).</summary>
    public int LastTicketNumber { get; set; }
}

/// <summary>Masaların bulunduğu bölüm (Salon, Bahçe, Teras…).</summary>
public class DiningArea : BaseEntity, ITenantEntity
{
    public Guid BusinessId { get; set; }
    public Business? Business { get; set; }

    public string Name { get; set; } = string.Empty;

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>Bir bölümdeki masa.</summary>
public class DiningTable : BaseEntity, ITenantEntity
{
    public Guid BusinessId { get; set; }
    public Business? Business { get; set; }

    public Guid AreaId { get; set; }
    public DiningArea? Area { get; set; }

    public string Name { get; set; } = string.Empty;

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>
/// Gün başı → gün sonu arası çalışma dönemi. Gün başlatılmadan satış yapılmaz; dönem içinde kapanan adisyonlar
/// dönemin iş gününe (BusinessDate) yazılır — gece yarısından sonra kapanan adisyon da aynı güne sayılır.
/// </summary>
public class PosWorkPeriod : BaseEntity, ITenantEntity
{
    public Guid BusinessId { get; set; }
    public Business? Business { get; set; }

    /// <summary>Satışların yazıldığı iş günü (gün başlatıldığı andaki Türkiye tarihi).</summary>
    public DateOnly BusinessDate { get; set; }

    public DateTime StartedAtUtc { get; set; }
    public Guid StartedByUserId { get; set; }

    public DateTime? EndedAtUtc { get; set; }
    public Guid? EndedByUserId { get; set; }

    public bool IsOpen => EndedAtUtc is null;
}

/// <summary>Adisyon: bir masanın (ya da masasız hızlı satışın) sipariş ve ödeme kaydı.</summary>
public class PosTicket : BaseEntity, ITenantEntity
{
    public Guid BusinessId { get; set; }
    public Business? Business { get; set; }

    public int Number { get; set; }

    public Guid WorkPeriodId { get; set; }
    public PosWorkPeriod? WorkPeriod { get; set; }

    /// <summary>Masa; boşsa masasız hızlı satış (tezgâh).</summary>
    public Guid? TableId { get; set; }
    public DiningTable? Table { get; set; }

    public PosTicketStatus Status { get; set; } = PosTicketStatus.Open;

    public int? GuestCount { get; set; }

    public string? Note { get; set; }

    public PosDiscountKind DiscountKind { get; set; } = PosDiscountKind.None;

    /// <summary>Yüzde (0–100) ya da tutar; DiscountKind'a göre.</summary>
    public decimal DiscountValue { get; set; }

    public string? DiscountReason { get; set; }

    public DateTime OpenedAtUtc { get; set; }

    public DateTime? ClosedAtUtc { get; set; }
    public Guid? ClosedByUserId { get; set; }

    /// <summary>Hesap fişi yazdırıldı — masa "hesap istendi" olarak görünür.</summary>
    public DateTime? BillPrintedAtUtc { get; set; }

    /// <summary>Status = Merged ise kalemlerin taşındığı adisyon.</summary>
    public Guid? MergedIntoTicketId { get; set; }
}

/// <summary>
/// Adisyon kalemi. Ürün adı, boy ve fiyat sipariş anındaki değerle saklanır (sonradan fiyat değişse de adisyon değişmez).
/// Kaydedilmiş kalem silinmez: gerekçeyle iptal (satış/stok yok) ya da ikram (stoktan düşer, ciroya girmez) edilir.
/// </summary>
public class PosTicketLine : BaseEntity, ITenantEntity
{
    public Guid BusinessId { get; set; }
    public Business? Business { get; set; }

    public Guid TicketId { get; set; }
    public PosTicket? Ticket { get; set; }

    public Guid DishSizeId { get; set; }
    public DishSize? DishSize { get; set; }

    public string ProductName { get; set; } = string.Empty;

    public string SizeName { get; set; } = string.Empty;

    public decimal UnitPrice { get; set; }

    public int Quantity { get; set; }

    public string? Note { get; set; }

    public PosLineStatus Status { get; set; } = PosLineStatus.Active;

    public string? StatusReason { get; set; }

    public DateTime? StatusChangedAtUtc { get; set; }
    public Guid? StatusChangedByUserId { get; set; }

    public decimal Amount => UnitPrice * Quantity;
}

/// <summary>Adisyona alınan (kısmi ya da tam) ödeme.</summary>
public class PosTicketPayment : BaseEntity, ITenantEntity
{
    public Guid BusinessId { get; set; }
    public Business? Business { get; set; }

    public Guid TicketId { get; set; }
    public PosTicket? Ticket { get; set; }

    /// <summary>Nakit ya da kart (Cash / Card).</summary>
    public PaymentMethod Method { get; set; }

    public decimal Amount { get; set; }

    /// <summary>Kart ödemesi POS cihazına gönderildiyse cihazın/ödeme kuruluşunun işlem referansı.</summary>
    public string? TerminalReference { get; set; }
}
