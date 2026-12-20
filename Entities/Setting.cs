using System;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using Dorbit.Framework.Attributes;
using Dorbit.Framework.Contracts.Abstractions;
using Dorbit.Framework.Contracts.Settings;
using Dorbit.Framework.Entities.Abstractions;
using Dorbit.Framework.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Dorbit.Framework.Entities;

[Index(nameof(Key), nameof(ModuleId), IsUnique = true)]
public class Setting : Entity
{
    [MaxLength(128), Required]
    public string Key { get; set; }

    public Guid ModuleId { get; set; }

    [MaxLength(512), Required]
    public string Type { get; set; }

    public bool IsEncrypted { get; set; }

    [MaxLength(128)]
    public string Access { get; set; }

    [MaxLength(100 * 1024)]
    public string Value { get; set; }

    public Setting()
    {
    }

    public Setting(Enum key, object value) : this(key.ToString(), value)
    {
    }

    public Setting(string key, object value)
    {
        Key = key;
        SetValue(value);
    }

    public Setting SetValue(object value)
    {
        if (value is not null)
        {
            var exceptedType = System.Type.GetType(Type);
            var valueType = value.GetType();
            if (!valueType.IsAssignableTo(exceptedType))
                throw new OperationException(FrameworkErrors.SettingValueIsInvalid)
                {
                    Data =
                    {
                        { "Key", Key },
                        { "ExeptedType", exceptedType },
                        { "ValueType", valueType },
                    }
                };
            Value = JsonSerializer.Serialize(value, JsonSerializerOptions.Web);
        }
        else Value = null;

        return this;
    }

    public object GetValue(object defaultValue = null)
    {
        try
        {
            var type = System.Type.GetType(Type);
            return (type is not null ? JsonSerializer.Deserialize(Value, type, JsonSerializerOptions.Web) : null);
        }
        catch (Exception)
        {
            return defaultValue;
        }
    }

    public T GetValue<T>(T defaultValue = default)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(Value, JsonSerializerOptions.Web);
        }
        catch (Exception)
        {
            return defaultValue;
        }
    }
}