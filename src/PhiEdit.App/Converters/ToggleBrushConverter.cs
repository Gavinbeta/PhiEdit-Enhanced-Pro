using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;

namespace PhiEdit.App.Converters;

/// <summary>
/// ToggleButton 的 IsChecked → 背景画刷：开=强调色高亮，关=普通底色。
/// 用于顶栏统一切换模板，避免 VisualState.Setters 恢复不同步。
/// </summary>
public sealed class ToggleBackgroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var on = value is bool checkedValue && checkedValue;
        var key = on ? "AccentFillColorDefaultBrush" : "SurfaceAltBrush";
        return Application.Current.Resources.TryGetValue(key, out var brush) && brush is Brush result
            ? result
            : new SolidColorBrush(on ? Microsoft.UI.Colors.Orange : Microsoft.UI.Colors.DimGray);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>
/// ToggleButton 的 IsChecked → 前景画刷：开=黑色，关=主文字色。
/// </summary>
public sealed class ToggleForegroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var on = value is bool checkedValue && checkedValue;
        if (on)
        {
            return new SolidColorBrush(Microsoft.UI.Colors.Black);
        }
        return Application.Current.Resources.TryGetValue("TextPrimaryBrush", out var brush) && brush is Brush result
            ? result
            : new SolidColorBrush(Microsoft.UI.Colors.White);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
