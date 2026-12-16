using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Dorbit.Framework.Attributes;
using Dorbit.Framework.Contracts.Settings;
using Dorbit.Framework.Services.Abstractions;
using Dorbit.Framework.Utils.Cryptography;
using Microsoft.Extensions.DependencyInjection;

namespace Dorbit.Framework;

[ServiceRegister(Lifetime = ServiceLifetime.Singleton)]
internal class FrameworkModule : IModule
{
    internal static readonly AesHelper AesHelper = new("xZncxnz4Kct2UEVJdF1oisdVZOYb6KGqiHO2t9RROMQa5a5C1a"u8.ToArray());

    public Guid Id { get; } = Guid.Parse("764d6480-298d-4495-b135-5502d86ff4f5");
    public string Name { get; } = "Dorbit Framework";
    public string Version { get; } = "1.0.0";

    public byte[] Encrypt(byte[] data)
    {
        return AesHelper.Encrypt(data);
    }

    public byte[] Decrypt(byte[] data)
    {
        return AesHelper.Decrypt(data);
    }

    public Task<List<SettingDefinition>> GetAllSettingDefinitionAsync()
    {
        return Task.FromResult<List<SettingDefinition>>([]);
    }

    public Task<List<string>> GetAllTranslationItemAsync()
    {
        return Task.FromResult<List<string>>([]);
    }
}