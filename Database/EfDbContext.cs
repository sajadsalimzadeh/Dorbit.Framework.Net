using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Dorbit.Framework.Attributes;
using Dorbit.Framework.Contracts;
using Dorbit.Framework.Contracts.Databases;
using Dorbit.Framework.Contracts.Entities;
using Dorbit.Framework.Contracts.Loggers;
using Dorbit.Framework.Database.Abstractions;
using Dorbit.Framework.Entities.Abstractions;
using Dorbit.Framework.Exceptions;
using Dorbit.Framework.Extensions;
using Dorbit.Framework.Services;
using Dorbit.Framework.Services.Abstractions;
using Dorbit.Framework.Utils.Json;
using EFCore.BulkExtensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Internal;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

// ReSharper disable SuspiciousTypeConversion.Global

namespace Dorbit.Framework.Database;

public abstract class EfDbContext : DbContext, IDbContext
{
    private readonly IServiceProvider _serviceProvider;
    private readonly EfTransactionContext _efTransactionContext;

    private IUserResolver UserResolver => field ??= _serviceProvider.GetService<IUserResolver>();
    private ITenantResolver TenantResolver => field ??= _serviceProvider.GetService<ITenantResolver>();
    private IServerResolver ServerResolver => field ??= _serviceProvider.GetService<IServerResolver>();
    private ISoftwareResolver SoftwareResolver => field ??= _serviceProvider.GetService<ISoftwareResolver>();
    private ILogger Logger => field ??= _serviceProvider.GetService<ILogger>();

    private CancellationToken _cancellationToken;


    private DatabaseProviderType? _providerType;

    public DatabaseProviderType ProviderType
    {
        get
        {
            if (_providerType.HasValue) return _providerType.Value;
            var providerName = Database.ProviderName;
            var ignoreCase = StringComparison.InvariantCultureIgnoreCase;
            if (providerName == null) _providerType = DatabaseProviderType.Unknown;
            else if (providerName.Contains("inmemory", ignoreCase)) _providerType = DatabaseProviderType.InMemory;
            else if (providerName.Contains("mysql", ignoreCase)) _providerType = DatabaseProviderType.MySql;
            else if (providerName.Contains("sqlserver", ignoreCase)) _providerType = DatabaseProviderType.SqlServer;
            else if (providerName.Contains("postgresql", ignoreCase)) _providerType = DatabaseProviderType.Postgres;
            else _providerType = DatabaseProviderType.Unknown;
            return _providerType.Value;
        }
    }

    protected EfDbContext(DbContextOptions options, IServiceProvider serviceProvider) : base(options)
    {
        _serviceProvider = serviceProvider;
        _efTransactionContext = new EfTransactionContext(this);
        _cancellationToken = serviceProvider.GetService<ICancellationTokenService>()?.Token ?? CancellationToken.None;

        base.ChangeTracker.AutoDetectChangesEnabled = false;
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);

        optionsBuilder.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        OnModelCreatingVersion(modelBuilder);
        OnModelCreatingSequence(modelBuilder);
        OnModelCreatingAddJsonFields(modelBuilder);
        OnModelCreatingAuditProperties(modelBuilder);
        OnModelCreatingExcludeMigrationByAttribute(modelBuilder);
    }

    private void OnModelCreatingAddJsonFields(ModelBuilder modelBuilder)
    {
        bool HasJsonAttribute(PropertyInfo propertyInfo)
        {
            return propertyInfo != null && propertyInfo.CustomAttributes.Any(a => a.AttributeType == typeof(JsonFieldAttribute));
        }

        if (modelBuilder == null)
            throw new ArgumentNullException(nameof(modelBuilder));

        var typeBase = typeof(TypeBase);
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var typeConfigurationSource = typeBase.GetField("_configurationSource", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(entityType)?.ToString();
            if (Enum.TryParse(typeConfigurationSource, out ConfigurationSource typeSource) && typeSource == ConfigurationSource.Convention) continue;

            var ignoredMembers = typeBase.GetField("_ignoredMembers", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(entityType) as Dictionary<string, ConfigurationSource>;

            bool NotIgnored(PropertyInfo property)
            {
                return property != null &&
                       (ignoredMembers == null || !ignoredMembers.ContainsKey(property.Name)) &&
                       property.CustomAttributes.All(a => a.AttributeType != typeof(NotMappedAttribute));
            }

            foreach (var clrProperty in entityType.ClrType.GetProperties().Where(x => NotIgnored(x) && HasJsonAttribute(x)))
            {
                var property = modelBuilder.Entity(entityType.ClrType).Property(clrProperty.PropertyType, clrProperty.Name);
                var modelType = clrProperty.PropertyType;

                if (clrProperty.PropertyType.IsGenericType)
                {
                    modelType = clrProperty.PropertyType.GetGenericArguments().First();
                }

                PolymorphismOptions polymorphismOptions = null;

                var jsonDerivedTypeAttributes = modelType.GetCustomAttributes<JsonDerivedTypeAttribute>().ToList();
                if (jsonDerivedTypeAttributes.Any())
                {
                    var jsonPolymorphicAttribute = modelType.GetCustomAttribute<JsonPolymorphicAttribute>();
                    polymorphismOptions = new PolymorphismOptions(jsonPolymorphicAttribute?.TypeDiscriminatorPropertyName ?? "$type")
                    {
                        DriveTypes = jsonDerivedTypeAttributes.ToList()
                    };
                }

                var converterType = typeof(JsonValueConverter<>).MakeGenericType(clrProperty.PropertyType);
                var converter = (ValueConverter)Activator.CreateInstance(converterType, [polymorphismOptions, null]);
                property.Metadata.SetValueConverter(converter);

                var valueComparer = typeof(JsonValueComparer<>).MakeGenericType(clrProperty.PropertyType);
                property.Metadata.SetValueComparer((ValueComparer)Activator.CreateInstance(valueComparer, []));
            }
        }
    }

    private void OnModelCreatingExcludeMigrationByAttribute(ModelBuilder modelBuilder)
    {
        foreach (var property in GetType().GetProperties())
        {
            var ignoreMigration = property.GetCustomAttribute<ExcludeMigrationAttribute>();
            if (ignoreMigration is null) continue;
            var clrType = property.PropertyType.GenericTypeArguments.FirstOrDefault();
            if (clrType is null) continue;
            modelBuilder.Entity(clrType).ToTable(property.Name, x => x.ExcludeFromMigrations());
        }
    }

    private void OnModelCreatingSequence(ModelBuilder modelBuilder)
    {
        foreach (var type in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var keys in type.GetForeignKeys().Where(x => x is { IsOwnership: false, DeleteBehavior: DeleteBehavior.Cascade }))
            {
                keys.DeleteBehavior = DeleteBehavior.NoAction;
            }

            foreach (var property in type.ClrType.GetProperties())
            {
                var sequenceAttribute = property.GetCustomAttribute<SequenceAttribute>();
                if (sequenceAttribute is null) continue;

                modelBuilder.HasSequence<int>(sequenceAttribute.Name, schema: sequenceAttribute.Schema)
                    .StartsAt(sequenceAttribute.StartAt)
                    .IncrementsBy(sequenceAttribute.IncrementsBy);

                var propertyBuilder = modelBuilder.Entity(type.ClrType).Property(property.Name);
                propertyBuilder.ValueGeneratedOnAdd();

                switch (ProviderType)
                {
                    case DatabaseProviderType.Postgres:
                        propertyBuilder.HasDefaultValueSql($"nextval('\"{sequenceAttribute.Schema}\".\"{sequenceAttribute.Name}\"')");
                        break;
                    case DatabaseProviderType.SqlServer:
                        propertyBuilder.HasDefaultValueSql($"NEXT VALUE FOR [{sequenceAttribute.Schema}].[{sequenceAttribute.Name}]");
                        break;
                }
            }
        }
    }

    private void OnModelCreatingVersion(ModelBuilder modelBuilder)
    {
        foreach (var type in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(IVersion).IsAssignableFrom(type.ClrType))
            {
                modelBuilder.Entity(type.ClrType)
                    .Property(nameof(IVersion.Version))
                    .IsConcurrencyToken();
            }
        }
    }

    private void OnModelCreatingAuditProperties(ModelBuilder modelBuilder)
    {
        foreach (var type in modelBuilder.Model.GetEntityTypes().Select(x => x.ClrType))
        {
            var entity = modelBuilder.Entity(type);
            if (typeof(ICreationAudit).IsAssignableFrom(type))
                entity.Property(nameof(ICreationAudit.CreatorName)).HasMaxLength(256);

            if (typeof(IModificationAudit).IsAssignableFrom(type))
                entity.Property(nameof(IModificationAudit.ModifierName)).HasMaxLength(256);

            if (typeof(IDeletionAudit).IsAssignableFrom(type))
                entity.Property(nameof(IDeletionAudit.DeleterName)).HasMaxLength(256);

            if (typeof(ITenantAudit).IsAssignableFrom(type))
                entity.Property(nameof(ITenantAudit.TenantName)).HasMaxLength(256);

            if (typeof(IServerAudit).IsAssignableFrom(type))
                entity.Property(nameof(IServerAudit.ServerName)).HasMaxLength(256);

            if (typeof(ISoftwareAudit).IsAssignableFrom(type))
                entity.Property(nameof(ISoftwareAudit.SoftwareName)).HasMaxLength(256);
        }
    }

    public void SetCancellationToken(CancellationToken cancellationToken)
    {
        _cancellationToken = cancellationToken;
    }

    public ITransaction BeginTransaction()
    {
        if (ProviderType == DatabaseProviderType.InMemory) return new InMemoryTransaction(_efTransactionContext);
        return _efTransactionContext.BeginTransaction();
    }

    public virtual IQueryable<TEntity> DbSet<TEntity, TKey>(bool excludeDeleted = true) where TEntity : class, IEntity<TKey>
    {
        var query = Set<TEntity>().AsNoTracking().Cast<TEntity>();
        if (excludeDeleted) query = query.ExcludeSoftDelete();
        return query.ExcludeArchive();
    }

    public virtual IQueryable<TEntity> DbSet<TEntity>(bool excludeDeleted = true) where TEntity : class, IEntity<Guid>
    {
        return DbSet<TEntity, Guid>(excludeDeleted);
    }

    public async Task<TEntity> InsertEntityAsync<TEntity, TKey>(TEntity entity, CancellationToken cancellationToken = default) where TEntity : class, IEntity<TKey>
    {
        cancellationToken = (cancellationToken.CanBeCanceled ? cancellationToken : _cancellationToken);


        entity.ValidateCreation<TEntity, TKey>();
        entity.GenerateKeyIfEmpty<TEntity, TKey>();
        entity.IncludeCreationAudit<TEntity, TKey>(UserResolver?.User);
        entity.GenerateInMemorySequences<TEntity, TKey>(ProviderType);

        if (entity is ITenantAudit tenantAudit) tenantAudit.IncludeTenantAudit(TenantResolver?.Tenant);
        if (entity is IServerAudit serverAudit) serverAudit.IncludeServerAudit(ServerResolver?.Server);
        if (entity is ISoftwareAudit softwareAudit) softwareAudit.IncludeSoftwareAudit(SoftwareResolver?.Software);
        if (entity is IAuditLog auditHistory) auditHistory.IncludeAudit(LogAction.Insert, UserResolver?.User);
        if (entity is IChangeLog changeLog) changeLog.IncludeChangeLogs();

        await AddAsync(entity, cancellationToken);
        await SaveChangesAsync(cancellationToken);
        return entity;
    }

    public Task<TEntity> InsertEntityAsync<TEntity>(TEntity entity, CancellationToken cancellationToken = default) where TEntity : class, IEntity<Guid>
    {
        return InsertEntityAsync<TEntity, Guid>(entity, cancellationToken);
    }

    public async Task<TEntity> UpdateEntityAsync<TEntity, TKey>(TEntity entity, DatabaseUpdateOptions<TEntity> options = null, CancellationToken cancellationToken = default)
        where TEntity : class, IEntity<TKey>
    {
        options ??= new DatabaseUpdateOptions<TEntity>();
        cancellationToken = (cancellationToken.CanBeCanceled ? cancellationToken : _cancellationToken);
        if (entity is IReadonly) throw new OperationException(FrameworkErrors.EntityIsReadonly);
        var entry = Entry(entity);
        entity.ValidateModification<TEntity, TKey>();

        ITransaction transaction = null;
        try
        {
            if (entity is IArchiveEntity)
            {
                transaction = BeginTransaction();
            }

            var user = UserResolver?.User;
            var originalEntity = (entity is IChangeLog or IArchiveEntity or IAuditLog or IVersion || options.IsCompareWithOriginal == true
                ? await DbSet<TEntity, TKey>().GetByIdAsync(entity.Id, cancellationToken)
                : null);

            if (entity is IVersion entityVersion && originalEntity is IVersion originalVersion && entityVersion.Version != originalVersion.Version)
                throw new OperationException(FrameworkErrors.RecordVersionMissMatchToUpdate);

            if (entity is IArchiveEntity && originalEntity is not null)
            {
                originalEntity.GenerateKey<TEntity, TKey>();

                if (originalEntity is IModificationTime archiveModificationTime)
                {
                    archiveModificationTime.ModificationTime = DateTime.UtcNow;
                }

                if (originalEntity is IModificationAudit archiveModificationAudit && user is not null)
                {
                    archiveModificationAudit.ModifierId = user.GetId().ToString();
                    archiveModificationAudit.ModifierName = user.GetUsername();
                }

                if (originalEntity is IArchiveEntity archiveEntity)
                {
                    archiveEntity.ArchiveTime = DateTime.UtcNow;
                }

                await AddAsync(originalEntity, cancellationToken);
                await SaveChangesAsync(cancellationToken);
            }

            if (entity is IChangeLog changeLog)
            {
                changeLog.ChangeLogs = (originalEntity as IChangeLog)?.ChangeLogs?.ToList() ?? [];

                var properties = entity.GetType().GetProperties();
                var userId = user?.GetId();
                foreach (var propertyInfo in properties.Where(x => x.GetCustomAttribute<ChangeLogAttribute>() is not null))
                {
                    var currentValue = propertyInfo.GetValue(entity);
                    var originalValue = (originalEntity is not null ? propertyInfo.GetValue(originalEntity) : null);

                    var metadata = entry.Metadata.FindProperty(propertyInfo.Name);
                    var comparer = metadata?.GetValueComparer();
                    var isEqual = comparer?.Equals(originalValue, currentValue) ?? Equals(originalValue, currentValue);

                    if (!isEqual)
                    {
                        changeLog.ChangeLogs.Add(new ChangeLogDto()
                        {
                            Timestamp = DateTime.UtcNow,
                            UserId = userId,
                            Property = propertyInfo.Name,
                            OldValue = (originalValue is not null ? JsonSerializer.Serialize(originalValue) : null),
                            NewValue = (currentValue is not null ? JsonSerializer.Serialize(currentValue) : null),
                        });
                    }
                }
            }

            if (entity is IAuditLog auditLog)
            {
                auditLog.Audits = (originalEntity as IAuditLog)?.Audits?.ToList() ?? [];
                auditLog.Audits.Add(new AuditLog()
                {
                    UserId = user?.GetId(),
                    Action = LogAction.Update,
                    Time = DateTime.UtcNow,
                });
            }

            if (options is DatabaseUpdateOptionsWithActionBuilder<TEntity> actionBuilder)
            {
                entity.IncludeModificationAudit<TEntity, TKey>(user);
                var query = DbSet<TEntity, TKey>().Where(x => x.Id.Equals(entity.Id));
                if (entity is IVersion version)
                {
                    var expectedVersion = version.Version;
                    query = query.Where(x => EF.Property<int>(x, nameof(IVersion.Version)) == expectedVersion);
                }

                var affectedRows = await query.ExecuteUpdateAsync(builder =>
                {
                    actionBuilder.Action(builder);

                    if (entity is IModificationTime modificationTime)
                    {
                        builder.SetProperty(p => EF.Property<DateTime>(p, nameof(IModificationTime.ModificationTime)), modificationTime.ModificationTime);
                    }

                    if (entity is IModificationAudit modificationAudit && user is not null)
                    {
                        builder.SetProperty(p => EF.Property<string>(p, nameof(IModificationAudit.ModifierId)), modificationAudit.ModifierId);
                        builder.SetProperty(p => EF.Property<string>(p, nameof(IModificationAudit.ModifierName)), modificationAudit.ModifierName);
                    }

                    if (entity is IVersion)
                    {
                        builder.SetProperty(p => EF.Property<int>(p, nameof(IVersion.Version)), p => EF.Property<int>(p, nameof(IVersion.Version)) + 1);
                    }

                    if (entity is IChangeLog { ChangeLogs: not null } changeLogBuilder)
                    {
                        builder.SetProperty(p => EF.Property<List<ChangeLogDto>>(p, nameof(IChangeLog.ChangeLogs)), changeLogBuilder.ChangeLogs);
                    }

                    if (entity is IAuditLog { Audits: not null } auditLogBuilder)
                    {
                        builder.SetProperty(p => EF.Property<List<AuditLog>>(p, nameof(IAuditLog.Audits)), auditLogBuilder.Audits);
                    }
                }, cancellationToken);

                if (affectedRows != 1) throw new OperationException(FrameworkErrors.NotRecortUpdated);
            }
            else
            {
                HashSet<string> propertyNames = null;
                if (options is DatabaseUpdateOptionsWithPropertyNames<TEntity> databaseUpdateRequestWithPropertyNames)
                {
                    propertyNames = databaseUpdateRequestWithPropertyNames.PropertyNames.ToHashSet();
                }
                else if (options is DatabaseUpdateOptionsWithMask<TEntity> databaseUpdateRequestWithMask)
                {
                    if (databaseUpdateRequestWithMask.Mask != typeof(TEntity))
                    {
                        propertyNames = databaseUpdateRequestWithMask.Mask.GetProperties().Select(x => x.Name).ToHashSet();
                    }
                }

                if (originalEntity is not null && options.IsCompareWithOriginal)
                {
                    var changedProperties = new HashSet<string>();
                    var properties = entry.Properties;
                    foreach (var propertyInfo in properties)
                    {
                        var property = propertyInfo.Metadata;
                        var currentValue = property.PropertyInfo.GetValue(entity);
                        var originalValue = property.PropertyInfo.GetValue(originalEntity);
                        var comparer = property?.GetValueComparer();
                        var isEqual = comparer?.Equals(originalValue, currentValue) ?? Equals(originalValue, currentValue);
                        if (!isEqual) changedProperties.Add(property.Name);
                    }

                    if (propertyNames is not null)
                    {
                        propertyNames = changedProperties.Where(x => propertyNames.Contains(x)).ToHashSet();
                    }
                    else
                    {
                        propertyNames = changedProperties;
                    }
                }

                if (propertyNames is not null)
                {
                    foreach (var propertyName in propertyNames)
                    {
                        entry.Property(propertyName).IsModified = true;
                    }
                }
                else
                {
                    entry.State = EntityState.Modified;
                }

                entity.IncludeModificationAudit<TEntity, TKey>(user);

                if (entity is ICreationTime creationTime) Entry(creationTime).Property(x => x.CreationTime).IsModified = false;
                if (entity is ICreationAudit creationAudit)
                {
                    Entry(creationAudit).Property(x => x.CreatorId).IsModified = false;
                    Entry(creationAudit).Property(x => x.CreatorName).IsModified = false;
                }

                var readonlyProperties = entity.GetReadonlyProperties<TEntity, TKey>();
                readonlyProperties.ForEach(property => Entry(entity).Property(property.Name).IsModified = false);

                if (entity is IVersion version)
                {
                    var property = Entry(entity).Property(nameof(IVersion.Version));
                    property.OriginalValue = version.Version;
                    property.CurrentValue = version.Version + 1;
                    property.IsModified = true;
                }

                await SaveChangesAsync(cancellationToken);
            }

            if (transaction is not null)
            {
                await transaction.CommitAsync();
            }

            if (options.IsReloadEntry) await entry.ReloadAsync(cancellationToken);

            return entity;
        }
        catch (Exception ex)
        {
            Logger?.Error(ex, ex.Message);
            throw;
        }
        finally
        {
            transaction?.Dispose();
        }
    }

    public Task<TEntity> UpdateEntityAsync<TEntity>(TEntity entity, DatabaseUpdateOptions<TEntity> databaseUpdateOptions = null, CancellationToken cancellationToken = default)
        where TEntity : class, IEntity<Guid>
    {
        return UpdateEntityAsync<TEntity, Guid>(entity, databaseUpdateOptions, cancellationToken);
    }

    public async Task<TEntity> DeleteEntityAsync<TEntity, TKey>(TEntity entity, CancellationToken cancellationToken = default) where TEntity : class, IEntity<TKey>
    {
        cancellationToken = (cancellationToken.CanBeCanceled ? cancellationToken : _cancellationToken);
        if (entity is IUnDeletable) throw new OperationException(FrameworkErrors.EntityIsUnDeletable);

        entity.ValidateDeletion<TEntity, TKey>();

        if (entity is ISoftDelete softDelete)
        {
            if (!softDelete.IsDeleted)
            {
                Entry(softDelete).State = EntityState.Unchanged;
                softDelete.IsDeleted = true;
                Entry(softDelete).Property(x => x.IsDeleted).IsModified = true;

                entity.IncludeDeletionAudit<TEntity, TKey>(UserResolver?.User);
                if (entity is IDeletionAudit deletionAudit)
                {
                    Entry(deletionAudit).Property(x => x.DeleterId).IsModified = true;
                    Entry(deletionAudit).Property(x => x.DeleterName).IsModified = true;
                }

                if (entity is IDeletionTime deletionTime)
                {
                    Entry(deletionTime).Property(x => x.DeletionTime).IsModified = true;
                }

                if (entity is IVersion version)
                {
                    var property = Entry(entity).Property(nameof(IVersion.Version));
                    property.OriginalValue = version.Version;
                    property.CurrentValue = version.Version + 1;
                    property.IsModified = true;
                }

                if (entity is IAuditLog auditLog)
                {
                    auditLog.IncludeAudit(LogAction.Delete, UserResolver?.User);
                    Entry(auditLog).Property(x => x.Audits).IsModified = true;
                }
            }
            else
            {
                Entry(softDelete).State = EntityState.Detached;
            }
        }
        else
        {
            Entry(entity).State = EntityState.Deleted;
        }

        await SaveChangesAsync(cancellationToken);
        return entity;
    }

    public Task<TEntity> DeleteEntityAsync<TEntity>(TEntity entity, CancellationToken cancellationToken = default) where TEntity : class, IEntity<Guid>
    {
        return DeleteEntityAsync<TEntity, Guid>(entity, cancellationToken);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        return SaveChangesAsync(true, cancellationToken);
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            if (acceptAllChangesOnSuccess && _efTransactionContext.Transactions.Count == 0)
            {
                ChangeTracker.Clear();
            }

            return result;
        }
        catch (Exception ex)
        {
            Logger?.Error(ex, ex.Message);
            throw;
        }
    }

    public Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken = (cancellationToken.CanBeCanceled ? cancellationToken : _cancellationToken);
        if (ProviderType != DatabaseProviderType.InMemory)
        {
            return Database.MigrateAsync(cancellationToken);
        }

        return Task.CompletedTask;
    }

    private DbCommand CreateCommand(string query, Dictionary<string, object> parameters)
    {
        var command = Database.GetDbConnection().CreateCommand();
        command.Transaction = Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = query;
        foreach (var item in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = item.Key;
            var value = item.Value;
            if (item.Value is Enum enumValue) value = Convert.ChangeType(enumValue, Enum.GetUnderlyingType(enumValue.GetType()));
            else if (item.Value is int) parameter.DbType = DbType.Int32;
            else if (item.Value is long) parameter.DbType = DbType.Int64;
            else if (item.Value is DateTime) parameter.DbType = DbType.DateTime;
            else if (item.Value is null) value = DBNull.Value;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        command.CommandType = CommandType.Text;
        return command;
    }

    public Task<int> ExecuteCommandAsync(FormattableString query, CancellationToken cancellationToken = default)
    {
        cancellationToken = (cancellationToken.CanBeCanceled ? cancellationToken : _cancellationToken);
        return Database.ExecuteSqlInterpolatedAsync(query, cancellationToken: cancellationToken);
    }

    public async Task<List<TEntity>> ExecuteQueryAsync<TEntity>(string query, Dictionary<string, object> parameters, CancellationToken cancellationToken = default)
    {
        cancellationToken = (cancellationToken.CanBeCanceled ? cancellationToken : _cancellationToken);
        var result = new List<TEntity>();

        await Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var command = CreateCommand(query, parameters);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var columns = Enumerable
                .Range(0, reader.FieldCount)
                .ToDictionary(reader.GetName, i => i, StringComparer.OrdinalIgnoreCase);
            var mappings = typeof(TEntity)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.SetMethod?.IsPublic == true && p.GetIndexParameters().Length == 0 && columns.ContainsKey(p.Name))
                .Select(p => new { Property = p, Ordinal = columns[p.Name] })
                .ToArray();

            while (await reader.ReadAsync(cancellationToken))
            {
                var entity = Activator.CreateInstance<TEntity>();

                foreach (var mapping in mappings)
                {
                    var value = reader.GetValue(mapping.Ordinal);

                    mapping.Property.SetValue(entity, ConvertDbValue(value, mapping.Property.PropertyType));
                }

                result.Add(entity);
            }

            return result;
        }
        finally
        {
            await Database.CloseConnectionAsync();
        }
    }

    private static object ConvertDbValue(object value, Type targetType)
    {
        var underlyingType = Nullable.GetUnderlyingType(targetType);

        if (value is null or DBNull)
        {
            if (targetType.IsValueType && underlyingType is null)
                throw new InvalidCastException($"Cannot assign null to {targetType.Name}");

            return null;
        }

        var type = underlyingType ?? targetType;

        if (type.IsInstanceOfType(value)) return value;

        if (type.IsEnum)
        {
            return value is string text ? Enum.Parse(type, text, true) : Enum.ToObject(type, value);
        }

        if (type == typeof(Guid)) return Guid.Parse(value.ToString() ?? "");

        return Convert.ChangeType(value, type, System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task BulkInsertEntityAsync<TEntity, TKey>(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default) where TEntity : class, IEntity<TKey>
    {
        cancellationToken = (cancellationToken.CanBeCanceled ? cancellationToken : _cancellationToken);
        var user = UserResolver?.User;
        var tenant = TenantResolver?.Tenant;
        var server = ServerResolver?.Server;
        var software = SoftwareResolver?.Software;
        entities.ForEach(entity =>
        {
            entity.ValidateCreation<TEntity, TKey>();
            entity.IncludeCreationAudit<TEntity, TKey>(user);
            entity.GenerateKeyIfEmpty<TEntity, TKey>();
            entity.GenerateInMemorySequences<TEntity, TKey>(ProviderType);
            if (entity is ITenantAudit tenantAudit) tenantAudit.IncludeTenantAudit(tenant);
            if (entity is IServerAudit serverAudit) serverAudit.IncludeServerAudit(server);
            if (entity is ISoftwareAudit softwareAudit) softwareAudit.IncludeSoftwareAudit(software);
            if (entity is IChangeLog changeLog) changeLog.IncludeChangeLogs();
        });

        if (ProviderType == DatabaseProviderType.InMemory)
        {
            await AddRangeAsync(entities, cancellationToken);
            await SaveChangesAsync(cancellationToken);
            return;
        }

        await this.BulkInsertAsync(entities, config, cancellationToken: cancellationToken);
    }

    public Task BulkInsertEntityAsync<TEntity>(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default) where TEntity : class, IEntity<Guid>
    {
        return BulkInsertEntityAsync<TEntity, Guid>(entities, config, cancellationToken);
    }

    public Task BulkUpdateEntityAsync<TEntity, TKey>(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default) where TEntity : class, IEntity<TKey>
    {
        if (typeof(TEntity).IsAssignableTo(typeof(IArchiveEntity)))
            throw new OperationException(FrameworkErrors.BulkUpdateNotSupportOnArchiveEntity);

        cancellationToken = (cancellationToken.CanBeCanceled ? cancellationToken : _cancellationToken);
        var user = UserResolver?.User;
        entities.ForEach(item => item.IncludeModificationAudit<TEntity, TKey>(user));

        if (ProviderType == DatabaseProviderType.InMemory)
        {
            UpdateRange(entities);
            return SaveChangesAsync(cancellationToken);
        }

        return this.BulkUpdateAsync(entities, config, cancellationToken: cancellationToken);
    }

    public Task BulkUpdateEntityAsync<TEntity>(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default) where TEntity : class, IEntity<Guid>
    {
        return BulkUpdateEntityAsync<TEntity, Guid>(entities, config, cancellationToken);
    }

    public Task BulkDeleteEntityAsync<TEntity, TKey>(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default) where TEntity : class, IEntity<TKey>
    {
        if (typeof(TEntity).IsAssignableTo(typeof(ISoftDelete)))
            throw new OperationException(FrameworkErrors.BulkDeleteNotSupportOnSoftDeleteEntity);

        cancellationToken = (cancellationToken.CanBeCanceled ? cancellationToken : _cancellationToken);
        return this.BulkDeleteAsync(entities, config, cancellationToken: cancellationToken);
    }

    public Task BulkDeleteEntityAsync<TEntity>(List<TEntity> entities, BulkConfig config = null, CancellationToken cancellationToken = default) where TEntity : class, IEntity<Guid>
    {
        return BulkDeleteEntityAsync<TEntity, Guid>(entities, config, cancellationToken);
    }
}