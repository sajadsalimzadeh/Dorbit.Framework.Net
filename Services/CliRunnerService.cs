using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ConsoleTools;
using Dorbit.Framework.Attributes;
using Dorbit.Framework.Commands;
using Dorbit.Framework.Commands.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Dorbit.Framework.Services;

[ServiceRegister]
public class CliRunnerService(IServiceProvider serviceProvider)
{
    private readonly CancellationToken _cancellationToken = default;

    public Task RunAsync()
    {
        var commands = serviceProvider.GetServices<ICommand>();
        return CreateMenus(commands.Where(x => x.IsRoot));
    }

    private Task CreateMenus(IEnumerable<ICommand> commands, bool isRoot = true)
    {
        var menu = new ConsoleMenu(Array.Empty<string>(), level: 0);
        foreach (var command in commands.OrderBy(x => x.Order))
        {
            menu.Add(command.Message, () =>
            {
                var context = new CommandContextCli();
                var parameters = command.GetParameters(context);
                foreach (var parameter in parameters)
                {
                    context.Log(parameter.Message);
                    if (parameter.DefaultValue is not null)
                    {
                        context.Log($" (Default: {parameter.DefaultValue})");
                    }

                    context.Log(":");
                    var input = Console.ReadLine();
                    context.Arguments.Add(parameter.Key, string.IsNullOrEmpty(input) ? parameter.DefaultValue : input);
                }

                var subCommands = command.GetSubCommands(context).ToList();
                if (subCommands.Any())
                {
                    CreateMenus(subCommands, false).Wait(_cancellationToken);
                }

                try
                {
                    command.InvokeAsync(context).Wait(_cancellationToken);
                }
                catch (Exception ex)
                {
                    context.Error(ex.Message);
                }

                context.Log("\nEnter any key to continue ...");
                Console.ReadLine();
                command.AfterEnterAsync(context).Wait();
            });
        }

        menu.Add(isRoot ? "Exit" : "Back", (m) => m.CloseMenu());

        menu.Configure(config =>
        {
            config.Selector = "-> ";
            config.Title = "Main menu";
            config.SelectedItemBackgroundColor = ConsoleColor.DarkCyan;
            config.EnableWriteTitle = true;
        });

        return menu.ShowAsync(_cancellationToken);
    }
}
