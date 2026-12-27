using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using TaneHesap.Application.Common.Interfaces;
using TaneHesap.Domain.Common;

namespace TaneHesap.Infrastructure.Persistence;

public class Repository<T> : IRepository<T> where T : BaseEntity
{
    private readonly ApplicationDbContext _context;
    private readonly DbSet<T> _set;

    public Repository(ApplicationDbContext context)
    {
        _context = context;
        _set = context.Set<T>();
    }

    public async Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => await _set.FirstOrDefaultAsync(e => e.Id == id, ct);

    public async Task<List<T>> ListAsync(Expression<Func<T, bool>>? predicate = null, CancellationToken ct = default)
    {
        IQueryable<T> query = _set;
        if (predicate is not null)
        {
            query = query.Where(predicate);
        }

        return await query.ToListAsync(ct);
    }

    public Task<bool> AnyAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default)
        => _set.AnyAsync(predicate, ct);

    public Task<decimal> SumAsync(Expression<Func<T, bool>> predicate, Expression<Func<T, decimal>> selector, CancellationToken ct = default)
        => _set.Where(predicate).SumAsync(selector, ct);

    public async Task LockAsync(Guid id, CancellationToken ct = default)
    {
        var table = _context.Model.FindEntityType(typeof(T))!.GetTableName();
        var sql = "SELECT 1 FROM \"" + table + "\" WHERE \"Id\" = {0} FOR UPDATE";
        await _context.Database.ExecuteSqlRawAsync(sql, new object[] { id }, ct);

        // Kilitten önce okunmuş kayıt eski olabilir; EF izlenen kaydı kendiliğinden tazelemez.
        var tracked = _set.Local.FirstOrDefault(e => e.Id == id);
        if (tracked is not null && _context.Entry(tracked).State == EntityState.Unchanged)
        {
            await _context.Entry(tracked).ReloadAsync(ct);
        }
    }

    public async Task AddAsync(T entity, CancellationToken ct = default) => await _set.AddAsync(entity, ct);

    public void Update(T entity) => _set.Update(entity);

    public void Remove(T entity) => _set.Remove(entity);
}
