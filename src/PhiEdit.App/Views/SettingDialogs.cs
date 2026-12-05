using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace PhiEdit.App.Views;

/// <summary>
/// 设置页的弹出式窗口（ContentDialog）。仅控件逻辑，不接入实际应用效果。
/// </summary>
public static class SettingDialogs
{
    private static Brush SecondaryBrush =>
        (Brush)Application.Current.Resources["TextSecondaryBrush"];

    /// <summary>
    /// 报错专用红色：忽略系统强调色设置，强制固定红色。
    /// 用于报错弹窗的标题与确认按钮。
    /// </summary>
    private static SolidColorBrush ErrorBrush => new(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xE8, 0x11, 0x23));

    /// <summary>
    /// 创建报错弹窗：标题红色加粗，确认按钮强调色强制为红色（忽略系统设置）。
    /// 属于打断性弹窗，必须关闭后才能操作其他内容。
    /// </summary>
    public static ContentDialog CreateError(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = new TextBlock
            {
                Text = title,
                FontSize = 24,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = ErrorBrush,
            },
            Content = message,
            PrimaryButtonText = "确定",
            DefaultButton = ContentDialogButton.Primary,
        };
        // 覆盖该弹窗范围内的强调色资源，使确认按钮强制红色，不受系统主题色影响。
        dialog.Resources["AccentButtonBackground"] = ErrorBrush;
        dialog.Resources["AccentButtonBackgroundPointerOver"] = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xC9, 0x0E, 0x1D));
        dialog.Resources["AccentButtonBackgroundPressed"] = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xA8, 0x0A, 0x18));
        dialog.Resources["AccentButtonForeground"] = new SolidColorBrush(Microsoft.UI.Colors.White);
        dialog.Resources["AccentButtonForegroundPointerOver"] = new SolidColorBrush(Microsoft.UI.Colors.White);
        dialog.Resources["AccentButtonForegroundPressed"] = new SolidColorBrush(Microsoft.UI.Colors.White);
        return dialog;
    }

    /// <summary>系统选色器窗口（对应"自定义"弹出项）。</summary>
    public static ContentDialog CreateColorPicker()
    {
        var root = new StackPanel { Spacing = 16, MinWidth = 420 };

        var picker = new ColorPicker
        {
            IsAlphaEnabled = false,
            IsHexInputVisible = true,
        };
        root.Children.Add(picker);

        root.Children.Add(new TextBlock
        {
            Text = "颜色预览",
            FontSize = 12,
            Foreground = SecondaryBrush,
        });

        var previewGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Auto },
            },
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        for (var i = 0; i < 4; i++)
        {
            var swatch = new Border
            {
                Height = 56,
                Margin = new Thickness(2),
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(picker.Color),
                Child = new TextBlock
                {
                    Text = "预览",
                    FontSize = 12,
                    Foreground = SecondaryBrush,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            picker.ColorChanged += (_, args) => swatch.Background = new SolidColorBrush(args.NewColor);
            Grid.SetRow(swatch, i / 2);
            Grid.SetColumn(swatch, i % 2);
            previewGrid.Children.Add(swatch);
        }
        root.Children.Add(previewGrid);

        return new ContentDialog
        {
            Title = "自定义强调色",
            Content = root,
            PrimaryButtonText = "完成",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
    }

    /// <summary>创建警告弹窗：标题比默认大两号，普通前景色，打断性。</summary>
    public static ContentDialog CreateWarning(string title, string message)
    {
        return new ContentDialog
        {
            Title = new TextBlock
            {
                Text = title,
                FontSize = 22,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = (Brush)Application.Current.Resources["TextPrimaryBrush"],
            },
            Content = message,
            PrimaryButtonText = "确定",
            DefaultButton = ContentDialogButton.Primary,
        };
    }

    /// <summary>资源包管理窗口。复用主窗口暴露的皮肤事件。</summary>
    public static ContentDialog CreateSkinManager(
        IReadOnlyList<string> skins,
        Action onImport,
        Action onApply,
        Action onDelete)
    {
        var root = new StackPanel { Spacing = 12, MinWidth = 440 };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var importButton = new Button { Content = "导入资源包" };
        importButton.Click += (_, _) => onImport();
        var applyButton = new Button { Content = "应用此皮肤" };
        applyButton.Click += (_, _) => onApply();
        var deleteButton = new Button { Content = "删除" };
        deleteButton.Click += (_, _) => onDelete();
        buttons.Children.Add(importButton);
        buttons.Children.Add(applyButton);
        buttons.Children.Add(deleteButton);
        root.Children.Add(buttons);

        var list = new ListView { MaxHeight = 240, SelectionMode = ListViewSelectionMode.Single };
        foreach (var skin in skins)
        {
            list.Items.Add(skin);
        }
        root.Children.Add(list);

        return new ContentDialog
        {
            Title = "资源包管理",
            Content = root,
            CloseButtonText = "关闭",
        };
    }
}
