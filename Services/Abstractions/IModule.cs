using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dorbit.Framework.Contracts.Settings;

namespace Dorbit.Framework.Services.Abstractions;

public interface IModule
{
    public Guid Id { get; }
    public string Name { get; }
    public string Version { get; }

    byte[] Encrypt(byte[] data);
    byte[] Decrypt(byte[] data);

    Task<List<SettingDefinition>> GetAllSettingDefinitionAsync();
    Task<List<string>> GetAllTranslationItemAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken = default);
}
