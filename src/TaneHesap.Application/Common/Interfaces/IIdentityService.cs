using TaneHesap.Domain.Enums;

namespace TaneHesap.Application.Common.Interfaces;

public record IdentityOperationResult(bool Succeeded, Guid? UserId, IReadOnlyList<string> Errors)
{
    public static IdentityOperationResult Success(Guid userId) => new(true, userId, Array.Empty<string>());
    public static IdentityOperationResult Failure(params string[] errors) => new(false, null, errors);
}

public record ApplicationUserInfo(
    Guid UserId,
    string Username,
    string FullName,
    UserRole Role,
    Guid? BusinessId,
    bool IsActive);

/// <summary>
/// Application katmanı ile ASP.NET Core Identity (Infrastructure) arasındaki köprü.
/// Kullanıcı oluşturma/güncelleme, şifre doğrulama ve TOTP secret yönetimi buradan yapılır.
/// bkz. Proje Raporu bölüm 2, 3.7.
/// </summary>
public interface IIdentityService
{
    /// <summary>SUPER_ADMIN veya ADMIN oluşturur (authenticator/2FA zorunlu roller).</summary>
    Task<IdentityOperationResult> CreateAdminOrSuperAdminAsync(
        string username, string password, string fullName, UserRole role, Guid? businessId);

    /// <summary>ADMIN tarafından çağrılır; EMPLOYEE oluşturur (2FA yok). bkz. bölüm 3.7.</summary>
    Task<IdentityOperationResult> CreateEmployeeAsync(
        Guid businessId, string username, string password, string fullName);

    /// <summary>İşletmenin kasa hesabını (rol Cashier, 2FA yok) oluşturur — yalnızca tam ekran kasaya girer. bkz. bölüm 3.17.</summary>
    Task<IdentityOperationResult> CreateCashierAsync(Guid businessId, string username, string password, string fullName);

    /// <summary>İşletmenin kasa hesabı (yoksa null).</summary>
    Task<ApplicationUserInfo?> GetCashierAsync(Guid businessId);

    /// <summary>
    /// Bir işletmedeki, verilen role sahip kullanıcının bilgilerini günceller (EMPLOYEE'de ADMIN,
    /// ADMIN'de SUPER_ADMIN tarafından çağrılır) — rol ve işletme eşleşmezse false döner.
    /// </summary>
    Task<bool> UpdateUserAsync(Guid userId, Guid businessId, UserRole role, string? fullName, string? username, string? newPassword);

    Task<bool> SetActiveAsync(Guid userId, bool isActive);

    /// <summary>
    /// İşletmedeki verilen roldeki kullanıcıyı ve açık oturumlarını (refresh token) siler; eşleşmezse false.
    /// Girdiği kayıtlar silinmez (CreatedByUserId ve denetim kayıtları geçmiş olarak kalır).
    /// </summary>
    Task<bool> DeleteUserAsync(Guid userId, Guid businessId, UserRole role);

    /// <summary>Kullanıcı adı/şifre doğrular; başarılıysa kullanıcı bilgisini döner.</summary>
    Task<ApplicationUserInfo?> ValidatePasswordAsync(string username, string password);

    Task<ApplicationUserInfo?> GetByIdAsync(Guid userId);

    Task<List<ApplicationUserInfo>> GetEmployeesByBusinessAsync(Guid businessId);

    /// <summary>İşletmedeki tüm kullanıcılar (ADMIN + EMPLOYEE, aktif/pasif) — işlem geçmişinde ad çözümleme ve filtre için.</summary>
    Task<List<ApplicationUserInfo>> GetUsersByBusinessAsync(Guid businessId);

    /// <summary>Bir işletmenin AKTİF ADMIN kullanıcılarını döner — in-app bildirimler bunlara gönderilir.</summary>
    Task<List<ApplicationUserInfo>> GetAdminsByBusinessAsync(Guid businessId);

    /// <summary>Bir işletmenin TÜM (aktif + pasif) ADMIN kullanıcılarını döner — SUPER_ADMIN yönetim ekranı içindir.</summary>
    Task<List<ApplicationUserInfo>> GetAllAdminsByBusinessAsync(Guid businessId);

    /// <summary>Sistemde en az bir SUPER_ADMIN var mı — uygulama açılışındaki tek seferlik ilk kurulum seed'i için kullanılır.</summary>
    Task<bool> AnySuperAdminExistsAsync();

}
