using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace PhiEdit.App.Views;

/// <summary>
/// 设置页的弹出式窗口（ContentDialog）。仅控件逻辑，不接入实际应用效果。
/// </summary>
public static class SettingDialogs
{
    private static Brush PrimaryBrush =>
        (Brush)Application.Current.Resources["TextPrimaryBrush"];
    private static Brush SecondaryBrush =>
        (Brush)Application.Current.Resources["TextSecondaryBrush"];

    /// <summary>系统选色器窗口（对应"自定义"弹出项）。</summary>
    public static ContentDialog CreateColorPicker()
    {
        var root = new StackPanel { Spacing = 16, MinWidth = 420 };

        var title = new TextBlock
        {
            Text = "选择自定义主题色",
            FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = PrimaryBrush,
        };
        root.Children.Add(title);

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
