using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Dorbit.Framework.Attributes;
using Dorbit.Framework.Contracts.Abstractions;
using Dorbit.Framework.Contracts.Identities;
using Dorbit.Framework.Entities;
using Dorbit.Framework.Entities.Abstractions;
using Dorbit.Framework.Exceptions;
using Dorbit.Framework.Extensions;
using Dorbit.Framework.Repositories;
using EFCore.BulkExtensions;
using Microsoft.EntityFrameworkCore;

namespace Dorbit.Framework.Services;

[ServiceRegister]
public class SettingService(SettingRepository settingRepository)
{
    private static readonly ConcurrentDictionary<string, Setting> Settings = new();

    public async Task InitAsync(CancellationToken cancellationToken)
    {
        var allSettings = await settingRepository.Set().ToListAsync(cancellationToken);
        foreach (var setting in allSettings)
        {
            Settings[setting.Key.ToLower()] = setting;
        }
    }

    public Dictionary<string, object> GetAll(IdentityDto identity, List<string> keys)
    {
        var dict = new Dictionary<string, object>();
        foreach (var setting in Settings.Values)
        {
            if (!keys.Any(k => string.Equals(setting.Key, k, StringComparison.OrdinalIgnoreCase))) continue;
            if (identity.HasAccess(setting.Access) && identity.HasAccess(setting.Access + "-Write") && identity.HasAccess(setting.Access + "-Save"))
                continue;

            dict.Add(setting.Key, setting.GetValue());
        }

        return dict;
    }

    public object Get(string key, object defaultValue = null)
    {
        return Get<object>(key, defaultValue);
    }

    public T Get<T>(string key, T defaultValue = default)
    {
        var setting = Settings.GetValueOrDefault(key.ToLower());
        if (setting is null) throw new OperationException(FrameworkErrors.SettingNotFound);
        return setting.GetValue(defaultValue);
    }

    public async Task SetAsync<T>(string key, T value)
    {
        var setting = Settings.GetValueOrDefault(key.ToLower());
        if (setting is null) throw new OperationException(FrameworkErrors.SettingNotFound);

        setting.SetValue(value);
        await settingRepository.UpdateAsync(setting);
        Settings[setting.Key] = setting;
    }

    public async Task SaveAllAsync(IdentityDto identity, Dictionary<string, object> dict)
    {
        var keys = dict.Keys.Select(x => x.ToLower());
        var settings = await settingRepository.Set().Where(x => keys.Contains(x.Key.ToLower())).ToListAsync();
        var updateEntities = new List<Setting>();
        foreach (var keyValue in dict)
        {
            var setting = settings.FirstOrDefault(x => x.Key == keyValue.Key);
            if (setting is null) throw new OperationException(FrameworkErrors.SettingNotFound);

            if (!identity.HasAccess(setting.Access) && !identity.HasAccess(setting.Access + "-Write") && !identity.HasAccess(setting.Access + "-Save") &&
                !identity.HasAccess(setting.Access + "-Set")) continue;

            setting.SetValue(keyValue.Value);
            updateEntities.Add(setting);
            Settings[keyValue.Key] = setting;
        }

        await settingRepository.BulkUpdateAsync(updateEntities, new BulkConfig()
        {
            PropertiesToInclude = [nameof(Setting.Value)]
        });
    }
}