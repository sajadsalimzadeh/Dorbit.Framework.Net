using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Dorbit.Framework.Entities.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Dorbit.Framework.Extensions;

public static class QueryableExtensions
{
    public static TEntity GetById<TEntity, TKey>(this IQueryable<TEntity> query, TKey id) where TEntity : IEntity<TKey>
    {
        return query.FirstOrDefault(x => x.Id.Equals(id));
    }

    public static TEntity GetById<TEntity>(this IQueryable<TEntity> query, Guid id) where TEntity : IEntity
    {
        return query.GetById<TEntity, Guid>(id);
    }

    public static Task<TEntity> GetByIdAsync<TEntity, TKey>(this IQueryable<TEntity> query, TKey id, CancellationToken cancellationToken = default) where TEntity : IEntity<TKey>
    {
        return query.FirstOrDefaultAsync(x => x.Id.Equals(id), cancellationToken);
    }

    public static Task<TEntity> GetByIdAsync<TEntity>(this IQueryable<TEntity> query, Guid id, CancellationToken cancellationToken = default) where TEntity : IEntity
    {
        return query.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public static Task<List<TEntity>> ToListAsyncBy<TEntity>(this IQueryable<TEntity> query, Expression<Func<TEntity, bool>> predicate,
        CancellationToken cancellationToken = default)
    {
        return query.Where(predicate).ToListAsync(cancellationToken: cancellationToken);
    }

    public static Task<List<TEntity>> ToListAsyncWithCache<TEntity>(this IQueryable<TEntity> query, string key, TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        return Framework.MemoryCache.GetValueWithLock(key, () => query.ToListAsync(cancellationToken: cancellationToken), duration);
    }

    public static Task<TEntity> FirstOrDefaultAsyncWithCache<TEntity>(this IQueryable<TEntity> query, Expression<Func<TEntity, bool>> predicate,
        string key,
        TimeSpan duration, CancellationToken cancellationToken = default)
    {
        return Framework.MemoryCache.GetValueWithLock(key, () => query.FirstOrDefaultAsync(predicate, cancellationToken: cancellationToken), duration);
    }

    public static Task<TEntity> FirstOrDefaultAsyncWithCache<TEntity>(this IQueryable<TEntity> query, string key, TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        return query.FirstOrDefaultAsyncWithCache(x => true, key, duration, cancellationToken);
    }

    public static Task<TEntity> GetByIdAsyncWithCache<TEntity>(this IQueryable<TEntity> query, Guid id, string keyPrefix, TimeSpan duration,
        CancellationToken cancellationToken = default) where TEntity : IEntity
    {
        return query.FirstOrDefaultAsyncWithCache(x => x.Id == id, $"{keyPrefix}-{id}", duration, cancellationToken: cancellationToken);
    }

    public static IQueryable<TEntity> WhereIf<TEntity>(this IQueryable<TEntity> query, Func<bool> condition,
        Expression<Func<TEntity, bool>> predicate)
    {
        return (condition() ? query.Where(predicate) : query);
    }

    public static IQueryable<TEntity> WhereIf<TEntity>(this IQueryable<TEntity> query, bool condition, Expression<Func<TEntity, bool>> predicate)
    {
        return condition ? query.Where(predicate) : query;
    }

    public static Task<int> CountWithCacheAsync<T>(this IQueryable<T> query, string key, TimeSpan timeSpan)
    {
        return query.WithCacheAsync((q) => q.CountAsync(), key, timeSpan);
    }

    public static IQueryable<TEntity> ExcludeSoftDelete<TEntity>(this IQueryable<TEntity> query)
    {
        if (typeof(ISoftDelete).IsAssignableFrom(typeof(TEntity)))
        {
            return query.Cast<ISoftDelete>().Where(x => !x.IsDeleted).Cast<TEntity>().AsQueryable();
        }

        return query;
    }

    public static IQueryable<TEntity> ExcludeArchive<TEntity>(this IQueryable<TEntity> query)
    {
        if (typeof(IArchiveEntity).IsAssignableFrom(typeof(TEntity)))
        {
            return query.Cast<IArchiveEntity>().Where(x => x.ArchiveTime == null).Cast<TEntity>().AsQueryable();
        }

        return query;
    }
}