namespace TaneHesap.Application.Pos;

/// <summary>POS cihazına gönderilen kart ödemesinin sonucu.</summary>
public record TerminalChargeResult(bool Approved, string? Reference, string? Message)
{
    public static TerminalChargeResult Approve(string reference) => new(true, reference, null);

    public static TerminalChargeResult Decline(string message) => new(false, null, message);
}

/// <summary>Cihaza gönderilen ödemenin bağlamı (adisyon no ve tutar; cihaz fişinde/ekranında görünür).</summary>
public record TerminalChargeRequest(Guid BusinessId, Guid TicketId, int TicketNumber, decimal Amount);

/// <summary>
/// Kart ödemesini fiziksel POS cihazına gönderme soyutlaması (Dependency Inversion): kasa servisi hangi cihaz /
/// ödeme kuruluşu (örn. iyzico Terminal API ile Pavo) kullanıldığını bilmez. Şimdilik <see cref="ManualPaymentTerminal"/>
/// kayıtlıdır; entegrasyon geldiğinde yalnızca yeni bir implementasyon yazılıp DI kaydı değiştirilir.
/// </summary>
public interface IPaymentTerminal
{
    /// <summary>Tutarı cihaza gönderir ve müşteri kartı okutunca sonucu döner.</summary>
    Task<TerminalChargeResult> ChargeAsync(TerminalChargeRequest request, CancellationToken ct = default);
}

/// <summary>
/// Cihaz entegrasyonu yokken: kasiyer tutarı POS cihazına elle girer; "POS'a gönder" ödemeyi onaylanmış sayar.
/// </summary>
public sealed class ManualPaymentTerminal : IPaymentTerminal
{
    public const string ManualReference = "MANUEL";

    public Task<TerminalChargeResult> ChargeAsync(TerminalChargeRequest request, CancellationToken ct = default)
        => Task.FromResult(TerminalChargeResult.Approve(ManualReference));
}
