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
using Microsoft.EntityFrameworkCore;

namespace Dorbit.Framework.Services;

[ServiceRegister]
public class SettingService(SettingRepository settingRepository)
{
    private static readonly ConcurrentDictionary<string, Setting> Settings = new();
    private static readonly ConcurrentDictionary<string, Type> SettingTypes = new();

    public async Task InitAsync(CancellationToken cancellationToken)
    {
        var allSettings = await settingRepository.Set().ToListAsync(cancellationToken);
        foreach (var setting in allSettings)
        {
            Settings[setting.Key.ToLower()] = setting;
        }

        var settingDtoType = typeof(ISettingDto);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var types = assembly.GetTypes().Where(x => x.IsClass && x.IsAssignableTo(settingDtoType)).ToList();
            foreach (var settingType in types)
            {
                if (Activator.CreateInstance(settingType) is ISettingDto settingDto)
                {
                    SettingTypes.TryAdd(settingDto.GetKey(), settingType);
                }
            }
        }
    }

    public T Get<T>(T defaultValue = null) where T : class, ISettingDto
    {
        var instance = Activator.CreateInstance<T>();
        return Get(instance.GetKey(), defaultValue ?? instance);
    }

    public T Get<T>(string key, T defaultValue) where T : class, ISettingDto
    {
        var setting = Settings.GetValueOrDefault(key);
        if (setting is not null) return setting.GetValue(defaultValue);

        setting = new Setting(key, defaultValue);
        try
        {
            settingRepository.InsertAsync(setting).Wait();
        }
        catch
        {
            // ignored
        }

        Settings[setting.Key] = setting;

        return setting.GetValue(defaultValue);
    }

    public JsonElement? Get(string key)
    {
        var setting = Settings.GetValueOrDefault(key);
        if (setting is not null && setting.Value.IsNotNullOrEmpty()) return JsonSerializer.Deserialize<JsonElement>(setting.Value);
        return null;
    }

    public async Task SetAsync<T>(T value) where T : class, ISettingDto
    {
        Validate(value);
        var key = value.GetKey();
        var setting = await settingRepository.Set().FirstOrDefaultAsync(x => x.Key == key);
        if (setting is null)
        {
            setting = new Setting(key, value);
            await settingRepository.InsertAsync(setting);
        }
        else
        {
            setting.SetValue(value);
            await settingRepository.UpdateAsync(setting);
        }

        Settings[setting.Key] = setting;
    }

    public async Task SaveAllAsync(Dictionary<string, JsonElement> dict)
    {
        var keys = dict.Keys;
        var settings = await settingRepository.Set().Where(x => keys.Contains(x.Key)).ToListAsync();
        var insertEntities = new List<Setting>();
        var updateEntities = new List<Setting>();
        foreach (var keyValue in dict)
        {
            var settingType = SettingTypes.GetValueOrDefault(keyValue.Key);
            if (settingType is null) return;
            var json = Get(keyValue.Key);
            var settingDto = Activator.CreateInstance(settingType);
            if(json.HasValue) settingDto.PatchObjectWithJson(json.Value, settingType, settingType);
            settingDto = settingDto.PatchObjectWithJson(keyValue.Value, settingType, settingType);
            Validate(settingDto);

            var setting = settings.FirstOrDefault(x => x.Key == keyValue.Key);
            if (setting is not null)
            {
                setting.SetValue(settingDto);
                updateEntities.Add(setting);
            }
            else
            {
                insertEntities.Add(setting = new Setting(keyValue.Key, settingDto));
            }

            Settings[keyValue.Key] = setting;
        }

        await settingRepository.BulkInsertAsync(insertEntities);
        await settingRepository.BulkUpdateAsync(updateEntities);
    }

    private static void Validate(object value)
    {
        if (value is not IEntityValidation validator) return;
        var error = new ModelValidationException();
        validator.Validate(error);
        error.ThrowIfHasError();
    }

    public JsonElement ApplyAuthentication(string key, JsonElement value, IdentityDto identity, bool isCheckSetMethod)
    {
        var type = SettingTypes.GetValueOrDefault(key.ToLower());
        if (type is null) return JsonSerializer.Deserialize<JsonElement>("{}");

        var jsonObject = JsonSerializer.Deserialize<JsonObject>(value.ToString());
        var properties = type.GetProperties();

        var typeAttr = type.GetCustomAttribute<AuthSettingAttribute>();
        if (typeAttr is not null)
        {
            foreach (var jsonProperty in value.EnumerateObject())
            {
                var propertyInfo = properties.FirstOrDefault(x => string.Equals(x.Name, jsonProperty.Name, StringComparison.OrdinalIgnoreCase));
                if (propertyInfo is not null)
                {
                    var propertyAccess = propertyInfo.GetCustomAttribute<AuthSettingAttribute>()?.Access ?? typeAttr.Access + "-" + propertyInfo.Name;
                    if (isCheckSetMethod)
                    {
                        var setAccess = propertyInfo.SetMethod?.GetCustomAttribute<AuthSettingAttribute>()?.Access ?? propertyAccess;
                        if (!identity.HasAccess(setAccess)) jsonObject.Remove(jsonProperty.Name);
                    }
                    else
                    {
                        var getAccess = propertyInfo.GetMethod?.GetCustomAttribute<AuthSettingAttribute>()?.Access ?? propertyAccess;
                        if (!identity.HasAccess(getAccess)) jsonObject.Remove(jsonProperty.Name);
                    }
                }
                else
                {
                    jsonObject.Remove(jsonProperty.Name);
                }
            }
        }

        return JsonSerializer.Deserialize<JsonElement>(jsonObject.ToString());
    }
}