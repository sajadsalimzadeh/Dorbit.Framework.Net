using System;
using System.Threading;
using System.Threading.Tasks;
using Dorbit.Framework.Database.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace Dorbit.Framework.Extensions;

public static class MigrationExtensions
{
    public static async Task MigrateAllAsync(this WebApplication app, CancellationToken cancellationToken = default)
    {
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        await sp.MigrateAllAsync(cancellationToken);
    }

    public static async Task MigrateAllAsync(this IServiceProvider serviceProvider, CancellationToken cancellationToken = default)
    {
        var logger = serviceProvider.GetService<ILogger>();
        var dbContextMigrators = serviceProvider.GetServices<IDbContextMigrator>();
        foreach (var migrator in dbContextMigrators)
        {
            try
            {
                await migrator.MigrateAsync(cancellationToken);
            }
            catch(Exception ex)
            {
                logger.Error(ex, "Migration Exception");
                throw;
            }
        }
    }
}