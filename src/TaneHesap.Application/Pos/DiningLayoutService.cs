using TaneHesap.Application.Common;
using TaneHesap.Application.Common.Exceptions;
using TaneHesap.Application.Common.Interfaces;
using TaneHesap.Domain.Entities;
using TaneHesap.Domain.Enums;

namespace TaneHesap.Application.Pos;

/// <summary>Salon/bölüm ve masa tanımları (ADMIN). Adisyon geçmişi olan masa silinmez, pasif yapılır.</summary>
public interface IDiningLayoutService
{
    Task<List<DiningAreaDto>> GetAllAsync(Guid businessId, CancellationToken ct = default);

    Task<DiningAreaDto> CreateAreaAsync(Guid businessId, SaveDiningAreaRequest request, Guid userId, CancellationToken ct = default);

    Task<DiningAreaDto> UpdateAreaAsync(Guid businessId, Guid areaId, SaveDiningAreaRequest request, Guid userId, CancellationToken ct = default);

    Task DeleteAreaAsync(Guid businessId, Guid areaId, CancellationToken ct = default);

    Task<DiningTableDto> CreateTableAsync(Guid businessId, SaveDiningTableRequest request, Guid userId, CancellationToken ct = default);

    Task<List<DiningTableDto>> BulkCreateTablesAsync(Guid businessId, BulkCreateTablesRequest request, Guid userId, CancellationToken ct = default);

    Task<DiningTableDto> UpdateTableAsync(Guid businessId, Guid tableId, SaveDiningTableRequest request, Guid userId, CancellationToken ct = default);

    Task DeleteTableAsync(Guid businessId, Guid tableId, CancellationToken ct = default);
}

public class DiningLayoutService : IDiningLayoutService
{
    private const int MaxBulkTables = 200;

    private readonly IUnitOfWork _unitOfWork;

    public DiningLayoutService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<List<DiningAreaDto>> GetAllAsync(Guid businessId, CancellationToken ct = default)
    {
        var areas = await _unitOfWork.Repository<DiningArea>().ListAsync(a => a.BusinessId == businessId, ct);
        var tables = await _unitOfWork.Repository<DiningTable>().ListAsync(t => t.BusinessId == businessId, ct);
        var tablesByArea = tables.ToLookup(t => t.AreaId);

        return areas
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Name)
            .Select(a => ToDto(a, tablesByArea[a.Id]))
            .ToList();
    }

    public async Task<DiningAreaDto> CreateAreaAsync(Guid businessId, SaveDiningAreaRequest request, Guid userId, CancellationToken ct = default)
    {
        var area = new DiningArea
        {
            BusinessId = businessId,
            Name = RequireName(request.Name, "Bölüm adı"),
            SortOrder = request.SortOrder,
            IsActive = request.IsActive,
            CreatedByUserId = userId
        };
        await _unitOfWork.Repository<DiningArea>().AddAsync(area, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        return ToDto(area, Array.Empty<DiningTable>());
    }

    public async Task<DiningAreaDto> UpdateAreaAsync(Guid businessId, Guid areaId, SaveDiningAreaRequest request, Guid userId, CancellationToken ct = default)
    {
        var area = await GetAreaAsync(businessId, areaId, ct);
        area.Name = RequireName(request.Name, "Bölüm adı");
        area.SortOrder = request.SortOrder;
        area.IsActive = request.IsActive;
        area.UpdatedByUserId = userId;
        area.UpdatedAtUtc = DateTime.UtcNow;
        _unitOfWork.Repository<DiningArea>().Update(area);
        await _unitOfWork.SaveChangesAsync(ct);

        var tables = await _unitOfWork.Repository<DiningTable>().ListAsync(t => t.AreaId == areaId, ct);
        return ToDto(area, tables);
    }

    public async Task DeleteAreaAsync(Guid businessId, Guid areaId, CancellationToken ct = default)
    {
        var area = await GetAreaAsync(businessId, areaId, ct);
        DeletionGuard.EnsureNotUsed(
            await _unitOfWork.Repository<DiningTable>().AnyAsync(t => t.AreaId == areaId, ct), "Bu bölüm", "masalarda");
        _unitOfWork.Repository<DiningArea>().Remove(area);
        await _unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<DiningTableDto> CreateTableAsync(Guid businessId, SaveDiningTableRequest request, Guid userId, CancellationToken ct = default)
    {
        await GetAreaAsync(businessId, request.AreaId, ct);
        var table = new DiningTable
        {
            BusinessId = businessId,
            AreaId = request.AreaId,
            Name = RequireName(request.Name, "Masa adı"),
            SortOrder = request.SortOrder,
            IsActive = request.IsActive,
            CreatedByUserId = userId
        };
        await _unitOfWork.Repository<DiningTable>().AddAsync(table, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        return ToDto(table);
    }

    public async Task<List<DiningTableDto>> BulkCreateTablesAsync(Guid businessId, BulkCreateTablesRequest request, Guid userId, CancellationToken ct = default)
    {
        await GetAreaAsync(businessId, request.AreaId, ct);
        if (request.From < 0 || request.To < request.From || request.To - request.From + 1 > MaxBulkTables)
        {
            throw new ValidationAppException($"Numara aralığı geçersiz (en fazla {MaxBulkTables} masa).");
        }

        var prefix = (request.Prefix ?? string.Empty).Trim();
        var repo = _unitOfWork.Repository<DiningTable>();
        var existingNames = (await repo.ListAsync(t => t.AreaId == request.AreaId, ct))
            .Select(t => t.Name.Trim().ToLowerInvariant())
            .ToHashSet();

        var created = new List<DiningTable>();
        for (var number = request.From; number <= request.To; number++)
        {
            var name = string.IsNullOrEmpty(prefix) ? number.ToString() : $"{prefix} {number}";
            if (existingNames.Contains(name.ToLowerInvariant()))
            {
                continue; // aynı adlı masa zaten var — iki kez açılmaz
            }

            var table = new DiningTable
            {
                BusinessId = businessId,
                AreaId = request.AreaId,
                Name = name,
                SortOrder = number,
                IsActive = true,
                CreatedByUserId = userId
            };
            await repo.AddAsync(table, ct);
            created.Add(table);
        }

        await _unitOfWork.SaveChangesAsync(ct);
        return created.Select(ToDto).ToList();
    }

    public async Task<DiningTableDto> UpdateTableAsync(Guid businessId, Guid tableId, SaveDiningTableRequest request, Guid userId, CancellationToken ct = default)
    {
        var table = await GetTableAsync(businessId, tableId, ct);
        await GetAreaAsync(businessId, request.AreaId, ct);
        if (!request.IsActive && await HasOpenTicketAsync(tableId, ct))
        {
            throw new ConflictAppException("Masada açık adisyon var; önce adisyonu kapatın ya da taşıyın.");
        }

        table.AreaId = request.AreaId;
        table.Name = RequireName(request.Name, "Masa adı");
        table.SortOrder = request.SortOrder;
        table.IsActive = request.IsActive;
        table.UpdatedByUserId = userId;
        table.UpdatedAtUtc = DateTime.UtcNow;
        _unitOfWork.Repository<DiningTable>().Update(table);
        await _unitOfWork.SaveChangesAsync(ct);
        return ToDto(table);
    }

    public async Task DeleteTableAsync(Guid businessId, Guid tableId, CancellationToken ct = default)
    {
        var table = await GetTableAsync(businessId, tableId, ct);
        DeletionGuard.EnsureNotUsed(
            await _unitOfWork.Repository<PosTicket>().AnyAsync(t => t.TableId == tableId, ct), "Bu masa", "adisyonlarda");
        _unitOfWork.Repository<DiningTable>().Remove(table);
        await _unitOfWork.SaveChangesAsync(ct);
    }

    private Task<bool> HasOpenTicketAsync(Guid tableId, CancellationToken ct)
        => _unitOfWork.Repository<PosTicket>().AnyAsync(t => t.TableId == tableId && t.Status == PosTicketStatus.Open, ct);

    private async Task<DiningArea> GetAreaAsync(Guid businessId, Guid areaId, CancellationToken ct)
    {
        var area = await _unitOfWork.Repository<DiningArea>().GetByIdAsync(areaId, ct);
        return area is not null && area.BusinessId == businessId ? area : throw new NotFoundException(nameof(DiningArea), areaId);
    }

    private async Task<DiningTable> GetTableAsync(Guid businessId, Guid tableId, CancellationToken ct)
    {
        var table = await _unitOfWork.Repository<DiningTable>().GetByIdAsync(tableId, ct);
        return table is not null && table.BusinessId == businessId ? table : throw new NotFoundException(nameof(DiningTable), tableId);
    }

    private static string RequireName(string? name, string label)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > 60)
        {
            throw new ValidationAppException($"{label} 1–60 karakter olmalı.");
        }

        return trimmed;
    }

    private static DiningAreaDto ToDto(DiningArea area, IEnumerable<DiningTable> tables) => new(
        area.Id, area.Name, area.SortOrder, area.IsActive,
        tables.OrderBy(t => t.SortOrder).ThenBy(t => t.Name).Select(ToDto).ToList());

    private static DiningTableDto ToDto(DiningTable table) => new(table.Id, table.AreaId, table.Name, table.SortOrder, table.IsActive);
}
