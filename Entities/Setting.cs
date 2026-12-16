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
    [MaxLength(32), Required]
    public string Key { get; set; }

    public Guid ModuleId { get; set; }

    public SettingType Type { get; set; }

    public bool IsEncrypted { get; set; }

    [MaxLength(64)]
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

    public Type GetValueType()
    {
        return Type switch
        {
            SettingType.String => typeof(string),
            SettingType.Int => typeof(int),
            SettingType.Boolean => typeof(bool),
            SettingType.Float => typeof(float),
            SettingType.Double => typeof(double),
            SettingType.DateTime => typeof(DateTime),
            _ => throw new ArgumentOutOfRangeException()
        };
    }

    public Setting SetValue(object value)
    {
        if (value is not null)
        {
            var exeptedType = GetValueType();
            var valueType = value.GetType();
            if (!valueType.IsAssignableTo(exeptedType))
                throw new OperationException(FrameworkErrors.SettingValueIsInvalid)
                {
                    Data =
                    {
                        { "Key", Key },
                        { "ExeptedType", exeptedType },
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
            return JsonSerializer.Deserialize(Value, GetValueType(), JsonSerializerOptions.Web);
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