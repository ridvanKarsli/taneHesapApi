using TaneHesap.Application.Common.Interfaces;
using TaneHesap.Domain.Entities;

namespace TaneHesap.Application.Pos;

public record PosMenuSizeDto(Guid Id, string Name, decimal SalePrice);

public record PosMenuItemDto(Guid DishId, string Name, string Category, List<PosMenuSizeDto> Sizes);

/// <summary>
/// Kasanın ürün düğmeleri: satışta olan ürünler ve boyları (fiyat dahil, maliyet/reçete yok — kasa hesabı
/// maliyeti görmez). Kategori boşsa "Diğer".
/// </summary>
public interface IPosMenuService
{
    Task<List<PosMenuItemDto>> GetMenuAsync(Guid businessId, CancellationToken ct = default);
}

public class PosMenuService : IPosMenuService
{
    public const string DefaultCategory = "Diğer";

    private readonly IUnitOfWork _unitOfWork;

    public PosMenuService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<List<PosMenuItemDto>> GetMenuAsync(Guid businessId, CancellationToken ct = default)
    {
        var dishes = await _unitOfWork.Repository<Dish>().ListAsync(d => d.BusinessId == businessId && d.IsActive, ct);
        var sizes = (await _unitOfWork.Repository<DishSize>().ListAsync(s => s.BusinessId == businessId && s.IsActive, ct)).ToLookup(s => s.DishId);

        return dishes
            .Select(d => new PosMenuItemDto(
                d.Id,
                d.Name,
                string.IsNullOrWhiteSpace(d.Category) ? DefaultCategory : d.Category.Trim(),
                sizes[d.Id].OrderBy(s => s.SalePrice).Select(s => new PosMenuSizeDto(s.Id, s.Name, s.SalePrice)).ToList()))
            .Where(item => item.Sizes.Count > 0)
            .OrderBy(item => item.Category == DefaultCategory).ThenBy(item => item.Category).ThenBy(item => item.Name)
            .ToList();
    }
}
