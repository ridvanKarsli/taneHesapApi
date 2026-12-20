using TaneHesap.Application.Common.Exceptions;
using TaneHesap.Application.Common.Interfaces;
using TaneHesap.Domain.Entities;
using TaneHesap.Domain.Enums;

namespace TaneHesap.Application.Pos;

/// <summary>Kasa modülünü açma/kapama ve işletmenin kasa hesabı (ADMIN). bkz. Proje Raporu bölüm 3.17.</summary>
public interface IPosSettingsService
{
    Task<PosSettingsDto> GetAsync(Guid businessId, CancellationToken ct = default);

    Task<PosSettingsDto> SetEnabledAsync(Guid businessId, bool isEnabled, CancellationToken ct = default);

    /// <summary>Kasa hesabını oluşturur (yoksa) ya da kullanıcı adı/şifre/aktiflik bilgisini günceller.</summary>
    Task<PosSettingsDto> SaveCashierAccountAsync(Guid businessId, SaveCashierAccountRequest request, CancellationToken ct = default);
}

/// <summary>Kasa ayar satırına erişim ve "modül açık mı" kuralı — kasa servisleri buradan geçer (tek kural, tek yer).</summary>
public static class PosModule
{
    public static async Task<PosSettings> GetOrCreateSettingsAsync(IUnitOfWork unitOfWork, Guid businessId, CancellationToken ct)
    {
        var repo = unitOfWork.Repository<PosSettings>();
        var settings = (await repo.ListAsync(s => s.BusinessId == businessId, ct)).FirstOrDefault();
        if (settings is not null)
        {
            return settings;
        }

        settings = new PosSettings { BusinessId = businessId, IsEnabled = false };
        await repo.AddAsync(settings, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return settings;
    }

    public static async Task<bool> IsEnabledAsync(IUnitOfWork unitOfWork, Guid businessId, CancellationToken ct)
        => await unitOfWork.Repository<PosSettings>().AnyAsync(s => s.BusinessId == businessId && s.IsEnabled, ct);

    public static async Task EnsureEnabledAsync(IUnitOfWork unitOfWork, Guid businessId, CancellationToken ct)
    {
        if (!await IsEnabledAsync(unitOfWork, businessId, ct))
        {
            throw new ConflictAppException("Bu işletmede kasa modülü kapalı. İşletme sahibi Kasa ayarlarından açabilir.");
        }
    }
}

public class PosSettingsService : IPosSettingsService
{
    private const string CashierFullName = "Kasa";

    private readonly IUnitOfWork _unitOfWork;
    private readonly IIdentityService _identityService;

    public PosSettingsService(IUnitOfWork unitOfWork, IIdentityService identityService)
    {
        _unitOfWork = unitOfWork;
        _identityService = identityService;
    }

    public async Task<PosSettingsDto> GetAsync(Guid businessId, CancellationToken ct = default)
    {
        var settings = (await _unitOfWork.Repository<PosSettings>().ListAsync(s => s.BusinessId == businessId, ct)).FirstOrDefault();
        var cashier = await _identityService.GetCashierAsync(businessId);
        return new PosSettingsDto(
            settings?.IsEnabled ?? false,
            cashier is null ? null : new PosCashierAccountDto(cashier.UserId, cashier.Username, cashier.IsActive));
    }

    public async Task<PosSettingsDto> SetEnabledAsync(Guid businessId, bool isEnabled, CancellationToken ct = default)
    {
        var settings = await PosModule.GetOrCreateSettingsAsync(_unitOfWork, businessId, ct);
        if (!isEnabled && await _unitOfWork.Repository<PosWorkPeriod>().AnyAsync(p => p.BusinessId == businessId && p.EndedAtUtc == null, ct))
        {
            throw new ConflictAppException("Kasada açık bir gün var. Kasa modülünü kapatmadan önce kasadan günü kapatın.");
        }

        settings.IsEnabled = isEnabled;
        settings.UpdatedAtUtc = DateTime.UtcNow;
        _unitOfWork.Repository<PosSettings>().Update(settings);
        await _unitOfWork.SaveChangesAsync(ct);
        return await GetAsync(businessId, ct);
    }

    public async Task<PosSettingsDto> SaveCashierAccountAsync(Guid businessId, SaveCashierAccountRequest request, CancellationToken ct = default)
    {
        var username = request.Username?.Trim() ?? string.Empty;
        if (username.Length < 3)
        {
            throw new ValidationAppException("Kasa kullanıcı adı en az 3 karakter olmalı.");
        }

        var password = string.IsNullOrWhiteSpace(request.Password) ? null : request.Password;
        var existing = await _identityService.GetCashierAsync(businessId);

        if (existing is null)
        {
            if (password is null)
            {
                throw new ValidationAppException("Yeni kasa hesabı için şifre girin.");
            }

            var created = await _identityService.CreateCashierAsync(businessId, username, password, CashierFullName);
            if (!created.Succeeded || created.UserId is null)
            {
                throw new ConflictAppException(string.Join(" ", created.Errors));
            }

            if (!request.IsActive)
            {
                await _identityService.SetActiveAsync(created.UserId.Value, false);
            }
        }
        else
        {
            await _identityService.UpdateUserAsync(existing.UserId, businessId, UserRole.Cashier, null, username, password);
            if (existing.IsActive != request.IsActive)
            {
                await _identityService.SetActiveAsync(existing.UserId, request.IsActive);
            }
        }

        return await GetAsync(businessId, ct);
    }
}
