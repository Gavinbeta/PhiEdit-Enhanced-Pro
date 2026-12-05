namespace PhiEdit.App.Services;

/// <summary>
/// 设置值的统一存储与变更通知。设置页写入，编辑器等消费方读取或订阅变更。
/// 仅内存态（不落盘），后续需要持久化时只需在本类内部扩展，不影响调用方。
/// </summary>
public static class SettingsStore
{
    private static readonly Dictionary<string, string> Values = new(StringComparer.Ordinal);

    /// <summary>注册默认值：仅当该键尚无值时写入，不触发变更通知。</summary>
    public static void EnsureDefault(string key, string value)
    {
        if (!Values.ContainsKey(key))
        {
            Values[key] = value;
        }
    }

    /// <summary>设置值变更事件，参数为设置键与新值。</summary>
    public static event Action<string, string>? Changed;

    /// <summary>读取设置值；不存在时返回 fallback（默认空字符串）。</summary>
    public static string Get(string key, string fallback = "")
    {
        return Values.TryGetValue(key, out var value) ? value : fallback;
    }

    /// <summary>读取布尔设置（"开" 为 true，其余为 false）。</summary>
    public static bool IsOn(string key, bool fallback = false)
    {
        return Values.TryGetValue(key, out var value)
            ? string.Equals(value, "开", StringComparison.Ordinal)
            : fallback;
    }

    /// <summary>读取数值设置；不存在或解析失败时返回 fallback。</summary>
    public static double GetNumber(string key, double fallback = 0)
    {
        return Values.TryGetValue(key, out var value) &&
               double.TryParse(value, System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out var number)
            ? number
            : fallback;
    }

    /// <summary>写入设置值并通知订阅者。</summary>
    public static void Set(string key, string value)
    {
        if (Values.TryGetValue(key, out var existing) && string.Equals(existing, value, StringComparison.Ordinal))
        {
            return;
        }
        Values[key] = value;
        Changed?.Invoke(key, value);
    }
}
