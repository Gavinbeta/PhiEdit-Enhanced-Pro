using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace PhiEdit.App.Controls;

/// <summary>TextBox 辅助：隐藏 WinUI 内置的清除（x）按钮。</summary>
public static class TextBoxHelper
{
    /// <summary>
    /// 隐藏 TextBox 模板中的 DeleteButton。
    /// 该按钮在获得焦点且有文本时会重新出现，因此在 Loaded / GotFocus / TextChanged 时反复隐藏。
    /// </summary>
    public static void HideClearButton(TextBox box)
    {
        box.Loaded += (_, _) => Apply(box);
        box.GotFocus += (_, _) => Apply(box);
        box.TextChanged += (_, _) => Apply(box);
    }

    private static void Apply(TextBox box)
    {
        var button = FindChild(box, "DeleteButton") as UIElement;
        if (button is not null)
        {
            button.Visibility = Visibility.Collapsed;
        }
    }

    private static DependencyObject? FindChild(DependencyObject parent, string name)
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement element && element.Name == name)
            {
                return child;
            }
            var found = FindChild(child, name);
            if (found is not null)
            {
                return found;
            }
        }
        return null;
    }
}
