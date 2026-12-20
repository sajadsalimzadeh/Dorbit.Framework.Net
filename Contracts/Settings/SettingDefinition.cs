using System;

namespace Dorbit.Framework.Contracts.Settings;

public abstract class SettingDefinition(string key, Type type, object defaultValue = null, string access = null, bool isEncrypted = false)
{
    public string Key { get; set; } = key;
    public Type Type { get; set; } = type;
    public string Access { get; set; } = access;
    public object DefaultValue { get; set; } = defaultValue;
    public bool IsEncrypted { get; set; } = isEncrypted;
}

public class SettingDefinition<T>(string key, T defaultValue, string access = null, bool isEncrypted = false)
    : SettingDefinition(key, typeof(T),  defaultValue, access, isEncrypted);