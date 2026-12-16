using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dorbit.Framework.Contracts;
using Dorbit.Framework.Contracts.Databases;
using Dorbit.Framework.Entities.Abstractions;
using EFCore.BulkExtensions;
using Microsoft.EntityFrameworkCore.Query;

namespace Dorbit.Framework.Database.Abstractions;

public interface IDbContext : IDbContextMigrator
{
    DatabaseProviderType ProviderType { get; }
    void SetCancellationToken(CancellationToken cancellationToken);

    IQueryable<TEntity> DbSet<TEntity, TKey>(bool excludeDeleted = true) where TEntity : class, IEntity<TKey>;
    IQueryable<TEntity> DbSet<TEntity>(bool excludeDeleted = true) where TEntity : class, IEntity<Guid>;

    Task<TEntity> InsertEntityAsync<TEntity, TKey>(TEntity entity, CancellationToken cancellationToken = default) where TEntity : class, IEntity<TKey>;
    Task<TEntity> InsertEntityAsync<TEntity>(TEntity entity, CancellationToken cancellationToken = default) where TEntity : class, IEntity<Guid>;

    Task<TEntity> UpdateEntityAsync<TEntity, TKey>(TEntity entity, DatabaseUpdateOptions<TEntity> options = null, CancellationToken cancellationToken = default) where TEntity : class, IEntity<TKey>;
    Task<TEntity> UpdateEntityAsync<TEntity>(TEntity entity, DatabaseUpdateOptions<TEntity> databaseUpdateOptions = null, CancellationToken cancellationToken = default) where TEntity : class, IEntity<Guid>;

    Task<TEntity> DeleteEntityAsync<TEntity, TKey>(TEntity entity, CancellationToken cancellationToken = default) where TEntity : class, IEntity<TKey>;
    Task<TEntity> DeleteEntityAsync<TEntity>(TEntity entity, CancellationToken cancellationToken = default) where TEntity : class, IEntity<Guid>;

    Task BulkInsertEntityAsync<TEntity, TKey>(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default) where TEntity : class, IEntity<TKey>;
    Task BulkInsertEntityAsync<TEntity>(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default) where TEntity : class, IEntity<Guid>;

    Task BulkUpdateEntityAsync<TEntity, TKey>(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default) where TEntity : class, IEntity<TKey>;
    Task BulkUpdateEntityAsync<TEntity>(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default) where TEntity : class, IEntity<Guid>;

    Task BulkDeleteEntityAsync<TEntity, TKey>(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default) where TEntity : class, IEntity<TKey>;
    Task BulkDeleteEntityAsync<TEntity>(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default) where TEntity : class, IEntity<Guid>;

    Task<int> ExecuteCommandAsync(FormattableString query, CancellationToken cancellationToken = default);
    Task<List<TEntity>> ExecuteQueryAsync<TEntity>(string query, Dictionary<string, object> parameters, CancellationToken cancellationToken = default);
    ITransaction BeginTransaction();
    int SaveChanges();
}