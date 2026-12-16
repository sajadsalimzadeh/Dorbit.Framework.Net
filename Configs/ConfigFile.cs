using System.Collections.Generic;

namespace Dorbit.Framework.Configs;

public class ConfigFile
{
    public string BasePath { get; set; }
    public long StorageCapacity { get; set; } = 1 * 1024 * 1024 * 1024;
    public int StorageMaxFileSize { get; set; } = 50 * 1024 * 1024;
    public int StorageMaxFileCount { get; set; } = 1000;
}