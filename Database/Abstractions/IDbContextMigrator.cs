using System.Threading;
using System.Threading.Tasks;

namespace Dorbit.Framework.Database.Abstractions;

public interface IDbContextMigrator
{
    Task MigrateAsync(CancellationToken cancellationToken = default);
}