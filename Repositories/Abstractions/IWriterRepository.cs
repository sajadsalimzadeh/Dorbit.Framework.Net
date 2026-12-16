using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dorbit.Framework.Contracts.Databases;
using Dorbit.Framework.Entities.Abstractions;
using EFCore.BulkExtensions;

namespace Dorbit.Framework.Repositories.Abstractions;

public interface IWriterRepository<TEntity, TKey> : IReaderRepository<TEntity, TKey> where TEntity : class, IEntity<TKey>
{
    Task<TEntity> InsertAsync(TEntity entity, CancellationToken cancellationToken = default);
    Task<TEntity> InsertWithPatchObjectAsync<TR>(TR patch, CancellationToken cancellationToken = default);

    Task<TEntity> UpdateAsync(TEntity entity, DatabaseUpdateOptions<TEntity> databaseUpdateOptions = null, CancellationToken cancellationToken = default);
    Task<TEntity> UpdateWithPatchObjectAsync<TPatch>(TKey key, TPatch patch, CancellationToken cancellationToken = default);
    Task<TEntity> UpdateWithPatchObjectAsync<TPatch>(TEntity entity, TPatch patch, CancellationToken cancellationToken = default);
    Task<TEntity> UpdateWithJsonAsync<TPatch>(TKey key, JsonElement patch, CancellationToken cancellationToken = default);
    Task<TEntity> UpdateWithJsonAsync<TPatch>(TEntity entity, JsonElement patch, CancellationToken cancellationToken = default);

    Task<TEntity> DeleteAsync(TEntity entity, CancellationToken cancellationToken = default);
    Task<TEntity> DeleteAsync(TKey id, CancellationToken cancellationToken = default);

    Task BulkInsertAsync(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default);
    Task BulkUpdateAsync(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default);
    Task BulkDeleteAsync(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default);
}

public interface IWriterRepository<TEntity> : IWriterRepository<TEntity, Guid> where TEntity : class, IEntity<Guid>;