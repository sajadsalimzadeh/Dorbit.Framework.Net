namespace Dorbit.Framework.Contracts.Databases;

public class DatabaseUpdateOptionsWithPropertyNames<TEntity>(params string[] propertyNames) : DatabaseUpdateOptions<TEntity>
{
    public string[] PropertyNames { get; } = propertyNames;
}