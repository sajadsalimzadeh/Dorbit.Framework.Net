namespace Dorbit.Framework.Contracts.Databases;

public class DatabaseUpdateOptions<TEntity>
{
    public bool IsReloadEntry { get; set; }
    public bool IsCompareWithOriginal { get; set; }
}