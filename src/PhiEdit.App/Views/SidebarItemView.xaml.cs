using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace PhiEdit.App.Views;

/// <summary>
/// 自定义侧栏菜单项：复刻 NavigationViewItem 外观（图标、选中条、展开箭头、缩进、悬停）。
/// </summary>
public sealed partial class SidebarItemView : UserControl
{
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(SidebarItemView),
            new PropertyMetadata("\uE80F", OnVisualChanged));
    public static readonly DependencyProperty LabelProperty =
        DependencyProperty.Register(nameof(Label), typeof(string), typeof(SidebarItemView),
            new PropertyMetadata("", OnVisualChanged));
    public static readonly DependencyProperty ItemTagProperty =
        DependencyProperty.Register(nameof(ItemTag), typeof(string), typeof(SidebarItemView),
            new PropertyMetadata(""));
    public static readonly DependencyProperty DepthProperty =
        DependencyProperty.Register(nameof(Depth), typeof(int), typeof(SidebarItemView),
            new PropertyMetadata(0, OnVisualChanged));
    public static readonly DependencyProperty IsGroupProperty =
        DependencyProperty.Register(nameof(IsGroup), typeof(bool), typeof(SidebarItemView),
            new PropertyMetadata(false, OnVisualChanged));
    public static readonly DependencyProperty IsExpandedProperty =
        DependencyProperty.Register(nameof(IsExpanded), typeof(bool), typeof(SidebarItemView),
            new PropertyMetadata(false, OnVisualChanged));
    public static readonly DependencyProperty IsSelectedVisualProperty =
        DependencyProperty.Register(nameof(IsSelectedVisual), typeof(bool), typeof(SidebarItemView),
            new PropertyMetadata(false, OnVisualChanged));
    public static readonly DependencyProperty IsCompactProperty =
        DependencyProperty.Register(nameof(IsCompact), typeof(bool), typeof(SidebarItemView),
            new PropertyMetadata(false, OnVisualChanged));

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string ItemTag { get => (string)GetValue(ItemTagProperty); set => SetValue(ItemTagProperty, value); }
    public int Depth { get => (int)GetValue(DepthProperty); set => SetValue(DepthProperty, value); }
    public bool IsGroup { get => (bool)GetValue(IsGroupProperty); set => SetValue(IsGroupProperty, value); }
    public bool IsExpanded { get => (bool)GetValue(IsExpandedProperty); set => SetValue(IsExpandedProperty, value); }
    public bool IsSelectedVisual { get => (bool)GetValue(IsSelectedVisualProperty); set => SetValue(IsSelectedVisualProperty, value); }
    public bool IsCompact { get => (bool)GetValue(IsCompactProperty); set => SetValue(IsCompactProperty, value); }

    public Thickness ItemPadding => new(8 + Depth * 20, 0, 4, 0);

    /// <summary>菜单项被点击（父项与普通项都触发，由宿主决定行为）。</summary>
    public event EventHandler? ItemClicked;

    public SidebarItemView()
    {
        InitializeComponent();
        ApplyVisual();
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SidebarItemView item)
        {
            item.ApplyVisual();
        }
    }

    private static readonly Microsoft.UI.Xaml.Media.SolidColorBrush WhiteBrush =
        new(Microsoft.UI.Colors.White);
    private static readonly Microsoft.UI.Xaml.Media.SolidColorBrush TransparentBrush =
        new(Microsoft.UI.Colors.Transparent);

    /// <summary>安全地取主题画刷，资源缺失时回退到透明。</summary>
    private static Microsoft.UI.Xaml.Media.Brush GetThemeBrush(string key) =>
        Application.Current?.Resources.TryGetValue(key, out var value) == true && value is Microsoft.UI.Xaml.Media.Brush brush
            ? brush
            : TransparentBrush;

    private void ApplyVisual()
    {
        SelectionBar.Visibility = IsSelectedVisual ? Visibility.Visible : Visibility.Collapsed;
        ChevronIcon.Visibility = IsGroup && !IsCompact ? Visibility.Visible : Visibility.Collapsed;
        ChevronIcon.Glyph = IsExpanded ? "\uE70E" : "\uE70D";
        ItemLabel.Visibility = IsCompact ? Visibility.Collapsed : Visibility.Visible;
        var selected = IsSelectedVisual;
        // 选中竖线跟随系统主题色（SystemAccentColor 是 Color 资源，需转换为画刷）。
        if (Application.Current?.Resources.TryGetValue("SystemAccentColor", out var accent) == true &&
            accent is Windows.UI.Color accentColor)
        {
            SelectionBar.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(accentColor);
        }
        // 可展开父项（帮助/设置）文字呈灰色，其余菜单项白色。
        var labelBrush = IsGroup
            ? GetThemeBrush("TextSecondaryBrush")
            : WhiteBrush;
        ItemLabel.Foreground = labelBrush;
        ItemIcon.Foreground = IsGroup ? labelBrush : WhiteBrush;
        // 选中项不加背景色，仅用左侧强调竖线与加粗文字标识。
        RootButton.Background = TransparentBrush;
        ItemLabel.FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        if (RootButton.Content is FrameworkElement content)
        {
            // 折叠前后图标横坐标保持一致（一级项左内边距均为 8）。
            content.Margin = IsCompact ? new Thickness(8, 0, 4, 0) : ItemPadding;
        }
    }

    private void OnClick(object sender, RoutedEventArgs e) => ItemClicked?.Invoke(this, EventArgs.Empty);

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (!IsSelectedVisual)
        {
            RootButton.Background = GetThemeBrush("AccentSoftBrush");
        }
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (!IsSelectedVisual)
        {
            RootButton.Background = TransparentBrush;
        }
    }
}
