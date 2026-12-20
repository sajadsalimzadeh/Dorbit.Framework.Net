using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dorbit.Framework.Attributes;
using Dorbit.Framework.Services;
using Dorbit.Framework.Services.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Dorbit.Framework.Hosts;

[ServiceSingleton]
public class TranslationHost(IServiceProvider serviceProvider) : BaseHostInterval(serviceProvider)
{
    protected override TimeSpan Interval { get; } = TimeSpan.FromMinutes(1);

    protected override async Task InvokeAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        var translationService = serviceProvider.GetRequiredService<TranslationService>();
        var translationItems = new List<string>();
        var modules = serviceProvider.GetServices<IModule>();
        foreach (var module in modules)
        {
            try
            {
                var items = await module.GetAllTranslationItemAsync(serviceProvider, cancellationToken);
                translationItems.AddRange(items);
            } catch (Exception e)
            {
                Logger.Error(e, e.Message);
            }
        }
        translationItems = translationItems.Distinct().ToList();
        await translationService.AddRangeAsync(translationItems);
    }
}
