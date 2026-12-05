using System.Text.Json;

namespace PhiEdit.App.Services;

/// <summary>
/// 设置值的持久化存储。所有设置保存在用户数据目录的 Settings.json 中：
/// 改设置即写该文件，读设置即直接读该文件（不使用内存缓存）。
/// </summary>
public static class SettingsStore
{
    private static readonly object Sync = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>设置配置文件路径。</summary>
    public static string ConfigPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PhiEditEnhancedPro", "Settings.json");

    /// <summary>设置值变更事件，参数为设置键与新值。</summary>
    public static event Action<string, string>? Changed;

    /// <summary>直接读取配置文件，返回全部键值；文件不存在或损坏时返回空字典。</summary>
    private static Dictionary<string, string> ReadAll()
    {
        try
        {
            if (!File.Exists(ConfigPath))
            {
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }
            var json = File.ReadAllText(ConfigPath);
            var data = JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions);
            return data is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(data, StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    /// <summary>把全部键值写回配置文件；先写临时文件再替换，避免半写状态。</summary>
    private static void WriteAll(Dictionary<string, string> values)
    {
        var directory = Path.GetDirectoryName(ConfigPath)!;
        Directory.CreateDirectory(directory);
        var temp = ConfigPath + $".tmp-{Guid.NewGuid():N}";
        try
        {
            var json = JsonSerializer.Serialize(values, JsonOptions);
            File.WriteAllText(temp, json);
            File.Move(temp, ConfigPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    /// <summary>
    /// 启动初始化：若配置文件不存在、为空或损坏，一次性写入全部默认值；
    /// 若已存在则只补齐缺失的键。整次操作只读一次、最多写一次，不触发变更通知。
    /// </summary>
    public static void InitializeIfMissing(IReadOnlyDictionary<string, string> defaults)
    {
        lock (Sync)
        {
            var existing = ReadAll();
            var fileExists = File.Exists(ConfigPath) && existing.Count > 0;

            if (fileExists)
            {
                var missing = defaults.Where(pair => !existing.ContainsKey(pair.Key)).ToList();
                if (missing.Count == 0)
                {
                    return;
                }
                foreach (var pair in missing)
                {
                    existing[pair.Key] = pair.Value;
                }
                WriteAll(existing);
                return;
            }

            // 首次启动或配置损坏：按默认值重建配置文件。
            WriteAll(new Dictionary<string, string>(defaults, StringComparer.Ordinal));
        }
    }

    /// <summary>读取设置值；不存在时返回 fallback（默认空字符串）。直接读配置文件。</summary>
    public static string Get(string key, string fallback = "")
    {
        lock (Sync)
        {
            return ReadAll().TryGetValue(key, out var value) ? value : fallback;
        }
    }

    /// <summary>读取布尔设置（"开" 为 true，其余为 false）。直接读配置文件。</summary>
    public static bool IsOn(string key, bool fallback = false)
    {
        lock (Sync)
        {
            return ReadAll().TryGetValue(key, out var value)
                ? string.Equals(value, "开", StringComparison.Ordinal)
                : fallback;
        }
    }

    /// <summary>读取数值设置；不存在或解析失败时返回 fallback。直接读配置文件。</summary>
    public static double GetNumber(string key, double fallback = 0)
    {
        lock (Sync)
        {
            return ReadAll().TryGetValue(key, out var value) &&
                   double.TryParse(value, System.Globalization.NumberStyles.Float,
                       System.Globalization.CultureInfo.InvariantCulture, out var number)
                ? number
                : fallback;
        }
    }

    /// <summary>写入设置值到配置文件并通知订阅者。</summary>
    public static void Set(string key, string value)
    {
        lock (Sync)
        {
            var values = ReadAll();
            if (values.TryGetValue(key, out var existing) && string.Equals(existing, value, StringComparison.Ordinal))
            {
                return;
            }
            values[key] = value;
            WriteAll(values);
        }
        Changed?.Invoke(key, value);
    }
}
