using TaneHesap.Domain.Enums;

namespace TaneHesap.Application.Pos;

// ---------- Kasa modülü ayarları (ADMIN) ----------

public record PosSettingsDto(bool IsEnabled, PosCashierAccountDto? CashierAccount);

public record PosCashierAccountDto(Guid UserId, string Username, bool IsActive);

public record SetPosEnabledRequest(bool IsEnabled);

/// <summary>Kasa hesabını oluşturur ya da günceller; güncellemede şifre boşsa değişmez.</summary>
public record SaveCashierAccountRequest(string Username, string? Password, bool IsActive = true);

// ---------- Salon / masa tanımları (ADMIN) ----------

public record DiningAreaDto(Guid Id, string Name, int SortOrder, bool IsActive, List<DiningTableDto> Tables);

public record DiningTableDto(Guid Id, Guid AreaId, string Name, int SortOrder, bool IsActive);

public record SaveDiningAreaRequest(string Name, int SortOrder, bool IsActive = true);

public record SaveDiningTableRequest(Guid AreaId, string Name, int SortOrder, bool IsActive = true);

/// <summary>"Masa 1" … "Masa 20" gibi toplu masa açma.</summary>
public record BulkCreateTablesRequest(Guid AreaId, string Prefix, int From, int To);

// ---------- Gün başı / gün sonu ----------

public record PosWorkPeriodDto(Guid Id, DateOnly BusinessDate, DateTime StartedAtUtc, DateTime? EndedAtUtc);

/// <summary>Kasanın açılış bilgisi: modül açık mı, açık gün var mı.</summary>
public record PosStatusDto(bool IsEnabled, PosWorkPeriodDto? CurrentPeriod, DateOnly Today);

/// <summary>Bir iş gününün kasa özeti (gün sonu ekranı ve Gün Sonu sayfası).</summary>
public record PosDaySummaryDto(
    DateOnly Date,
    bool IsPeriodOpen,
    int OpenTicketCount,
    decimal OpenTicketTotal,
    int ClosedTicketCount,
    decimal Cash,
    decimal Card,
    decimal Total,
    decimal DiscountTotal,
    decimal GiftTotal,
    decimal VoidTotal,
    int GuestCount);

// ---------- Masa ekranı ----------

public record PosFloorDto(PosWorkPeriodDto? CurrentPeriod, List<PosFloorAreaDto> Areas, List<PosTicketSummaryDto> QuickTickets);

public record PosFloorAreaDto(Guid Id, string Name, List<PosFloorTableDto> Tables);

public record PosFloorTableDto(Guid Id, string Name, List<PosTicketSummaryDto> Tickets);

public record PosTicketSummaryDto(
    Guid Id, int Number, Guid? TableId, decimal Total, decimal Remaining, int ItemCount,
    DateTime OpenedAtUtc, bool BillPrinted, int? GuestCount);

// ---------- Adisyon ----------

public record PosTicketDto(
    Guid Id,
    int Number,
    PosTicketStatus Status,
    Guid? TableId,
    string? TableName,
    string? AreaName,
    int? GuestCount,
    string? Note,
    PosDiscountKind DiscountKind,
    decimal DiscountValue,
    string? DiscountReason,
    decimal Subtotal,
    decimal GiftTotal,
    decimal DiscountAmount,
    decimal Total,
    decimal Paid,
    decimal Remaining,
    DateOnly BusinessDate,
    DateTime OpenedAtUtc,
    DateTime? ClosedAtUtc,
    DateTime? BillPrintedAtUtc,
    Guid? MergedIntoTicketId,
    List<PosTicketLineDto> Lines,
    List<PosTicketPaymentDto> Payments);

public record PosTicketLineDto(
    Guid Id, Guid DishSizeId, string ProductName, string SizeName, decimal UnitPrice, int Quantity, decimal Amount,
    string? Note, PosLineStatus Status, string? StatusReason, DateTime CreatedAtUtc, DateTime? StatusChangedAtUtc);

public record PosTicketPaymentDto(Guid Id, PaymentMethod Method, decimal Amount, string? TerminalReference, DateTime CreatedAtUtc);

/// <summary>Masada (ya da masasız) yeni adisyon; ilk siparişin kalemleri aynı istekle verilebilir (boş adisyon kalmasın).</summary>
public record OpenTicketRequest(Guid? TableId, int? GuestCount, List<NewTicketLine>? Lines = null);

public record NewTicketLine(Guid DishSizeId, int Quantity, string? Note);

public record AddTicketLinesRequest(List<NewTicketLine> Lines);

/// <summary>Kalemin (bir kısmının) iptali ya da ikramı; gerekçe zorunlu.</summary>
public record ChangeLineStatusRequest(int Quantity, string Reason);

public record SetDiscountRequest(PosDiscountKind Kind, decimal Value, string? Reason);

public record UpdateTicketInfoRequest(int? GuestCount, string? Note);

public record MoveTicketRequest(Guid TableId);

public record MergeTicketRequest(Guid TargetTicketId);

public record SplitItem(Guid LineId, int Quantity);

/// <summary>
/// Seçili kalemleri (adetleriyle) başka bir adisyona taşır: hedef adisyon verilirse ona, verilmezse hedef masada
/// (o da verilmezse aynı masada) yeni bir adisyona.
/// </summary>
public record SplitTicketRequest(List<SplitItem> Items, Guid? TargetTicketId, Guid? TargetTableId);

/// <summary>Ödeme. Kartta SendToTerminal = true ise tutar POS cihazına gönderilir (bkz. IPaymentTerminal).</summary>
public record AddPaymentRequest(PaymentMethod Method, decimal Amount, bool SendToTerminal);
