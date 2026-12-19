using System.IO;
using System.Text;
using System.Text.Json;

namespace CircuitSim.App.Services;

/// <summary>元件“待选区”（收藏）的本地持久化。失败时静默回退为空集合，不影响使用。</summary>
public static class ComponentFavorites
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
    };

    public static string FilePath { get; set; } = BuildDefaultPath();

    private static string BuildDefaultPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "CircuitSim",
        "favorites.json");

    public static HashSet<string> Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new HashSet<string>(ComponentLibrary.DefaultFavoriteKeys, StringComparer.OrdinalIgnoreCase);
            }
            var keys = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath, Encoding.UTF8), Options);
            return keys is null
                ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(keys.Where(key => !string.IsNullOrWhiteSpace(key)), StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new HashSet<string>(ComponentLibrary.DefaultFavoriteKeys, StringComparer.OrdinalIgnoreCase);
        }
    }

    public static void Save(IEnumerable<string> keys)
    {
        try
        {
            string? directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }
            File.WriteAllText(
                FilePath,
                JsonSerializer.Serialize(keys.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), Options),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch
        {
            // 待选区是便捷功能，磁盘不可写时保留内存状态即可。
        }
    }
}
