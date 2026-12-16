namespace Dorbit.Framework.Contracts.Settings;

public class SettingDefinition
{
    public string Key { get; set; }
    public string Access { get; set; }
    public SettingType Type { get; set; }
    public bool IsEncrypted { get; set; }
    public string DefaultValue { get; set; }
}