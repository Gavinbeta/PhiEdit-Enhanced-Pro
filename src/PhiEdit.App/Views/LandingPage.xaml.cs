using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using PhiEdit.App.Services;
using PhiEdit.Core.Charts;
using Windows.System;
using Windows.UI.Core;

namespace PhiEdit.App.Views;

/// <summary>导航页标签的统一定义。修改页面标识时只需改这里与 XAML 的 Tag。</summary>
internal static class NavTags
{
    public const string Home = "home";
    public const string Library = "library";
    public const string New = "new";
    public const string Render = "render";
    public const string Bpm = "bpm";
    public const string Convert = "convert";
    public const string About = "about";
    public const string Debug = "debug";
    public const string DevEditor = "dev-editor";
    public const string Exit = "exit";

    // 帮助子页
    public const string HelpHome = "help-home";
    public const string HelpLibrary = "help-library";
    public const string HelpEditor = "help-editor";
    public const string HelpRender = "help-render";
    public const string HelpAudio = "help-audio";

    // 设置子页
    public const string SettingsHome = "settings-home";
    public const string SettingsAppearance = "settings-appearance";
    public const string SettingsShortcuts = "settings-shortcuts";
    public const string SettingsLibrary = "settings-library";
    public const string SettingsEditor = "settings-editor";
    public const string SettingsRender = "settings-render";
    public const string SettingsAudio = "settings-audio";
    public const string SettingsStability = "settings-stability";
    public const string SettingsNotify = "settings-notify";
    public const string SettingsUpdate = "settings-update";
}

/// <summary>谱面库卡片的展示模型，携带背景图与原始条目。</summary>
public sealed class LibraryCard
{
    public LibraryCard(ChartLibraryItem item, string? backgroundPath, double cardWidth, double cardHeight)
    {
        Item = item;
        CardWidth = cardWidth;
        CardHeight = cardHeight;
        Name = item.Name;
        Subtitle = item.Subtitle;
        var seconds = item.DurationSeconds > 0 ? (int)Math.Round(item.DurationSeconds) : 0;
        DurationLabel = seconds > 0
            ? $"{seconds / 60}分{seconds % 60}秒"
            : "时长未知";
        if (!string.IsNullOrWhiteSpace(backgroundPath) && File.Exists(backgroundPath))
        {
            try
            {
                Background = new BitmapImage(new Uri(backgroundPath));
            }
            catch
            {
                Background = null;
            }
        }
    }

    public ChartLibraryItem Item { get; }
    public double CardWidth { get; }
    public double CardHeight { get; }
    public string Name { get; }
    public string Subtitle { get; }
    public string DurationLabel { get; }
    public BitmapImage? Background { get; }
}

/// <summary>
/// 主界面特色功能导航页，基于 WinUI 3 原生 NavigationView（与系统设置应用同款侧栏）。
/// MenuItems：谱面库 / 开始 / 渲染；FooterMenuItems：设置 / 关于 / 退出。
/// 设置页采用系统设置风格卡片布局，并内置搜索框。
/// 谱面库支持按钮进入多选、Ctrl+A 全选自动进入多选、退出多选。
/// </summary>
public sealed partial class LandingPage : UserControl
{
    public event EventHandler? StartRequested;
    public event EventHandler? NewChartRequested;
    public event EventHandler? OpenChartRequested;
    public event EventHandler? PreviewRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ExitRequested;

    /// <summary>开发用：从侧栏上区弹出空白编辑器窗口。</summary>
    public event EventHandler? DevEditorRequested;
    public event EventHandler? ImportSkinRequested;
    public event EventHandler? ApplySkinRequested;
    public event EventHandler? DeleteSkinRequested;
    public event EventHandler? LandingSkinSelectionChanged;
    public event EventHandler<ChartLibraryItem>? LibraryOpenRequested;
    public event EventHandler? LibraryImportRequested;
    public event EventHandler? LibraryNewRequested;
    public event EventHandler<IReadOnlyList<ChartLibraryItem>>? LibraryExportRequested;
    public event EventHandler<IReadOnlyList<ChartLibraryItem>>? LibraryDeleteRequested;
    public event EventHandler? LibraryOpenLocationRequested;
    public event EventHandler? LibraryExportAllRequested;
    public event EventHandler? LibraryListLinksRequested;
    public event EventHandler? LibraryCleanLinksRequested;
    public event EventHandler? LibraryRemoveCopiedRequested;
    public event EventHandler? LibraryChangeLocationRequested;
    public event EventHandler? ConvertToPezRequested;
    public event EventHandler? ConvertToPezpRequested;
    public event EventHandler? ResourcePackRequested;
    public event EventHandler? DebugWarningRequested;
    public event EventHandler? DebugToastRequested;
    public event EventHandler? DebugErrorRequested;
    public event EventHandler? DebugCreateBrokenRequested;

    private readonly List<LibraryCard> _libraryCards = new();

    private const double DefaultCardWidth = 340;
    private const double CardAspect = 100.0 / 170.0;

    public LandingPage()
    {
        InitializeComponent();
        LibraryList.KeyDown += OnLibraryKeyDown;

        // 开始页内容不足一屏时撑满视口，让确认创建按钮落在页面右下角；
        // 内容超出时保持自然高度，按钮随内容滚动，不遮挡卡片。
        StartScrollViewer.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Height > 0)
            {
                StartContentRoot.MinHeight = e.NewSize.Height - 16;
            }
        };
        StartMainFileName.SizeChanged += OnPathTextBlockSizeChanged;
        StartCoverFileName.SizeChanged += OnPathTextBlockSizeChanged;
        PhiEdit.App.Controls.TextBoxHelper.HideClearButton(StartMainBpmBox);

        LibraryList.Loaded += (_, _) =>
        {
            LibraryCardSizeSlider.Minimum = 200;
            LibraryCardSizeSlider.Maximum = 520;
            LibraryCardSizeSlider.Value = DefaultCardWidth;
            ApplyCardSize(DefaultCardWidth);
        };

        Sidebar.SizeChanged += (_, _) => ConstrainLowerMenu();
        Select(NavTags.Home);
    }

    /// <summary>
    /// 空间不足时压缩"展开的子列表"高度（下区整体不滚动），保证上区与下区基础项完整显示。
    /// 子列表压到极限仍不足时，由窗口最小尺寸兜底（MinimumWidth/MinimumHeight 等比设置）。
    /// </summary>
    private void ConstrainLowerMenu()
    {
        // 侧栏总高 - 标题48 - 上区6项 - 固定间隔13 - 下区5个一级项 - 底部内边距8
        const double fixedHeight = 48 + 6 * 40 + 40 + 5 * 40 + 8;
        var slack = Sidebar.ActualHeight - fixedHeight;
        if (slack <= 0)
        {
            // 空间连基础项都放不下：子列表压到最小由窗口最小尺寸兜底。
            SettingsChildrenScroll.MaxHeight = 80;
            HelpChildrenScroll.MaxHeight = 80;
            return;
        }
        // 同时只会展开一个列表：可用富余空间全部给展开项，避免明明有空白却出现滚动条。
        var allowed = Math.Max(80, slack);
        SettingsChildrenScroll.MaxHeight = allowed;
        HelpChildrenScroll.MaxHeight = allowed;
    }

    private IReadOnlyList<ChartLibraryItem> _libraryItems = Array.Empty<ChartLibraryItem>();
    private Func<ChartLibraryItem, string?>? _backgroundResolver;

    private void ApplyCardSize(double width)
    {
        if (LibraryList.ItemsPanelRoot is ItemsWrapGrid wrapGrid)
        {
            wrapGrid.ItemWidth = width;
            wrapGrid.ItemHeight = width * CardAspect;
        }
        LibraryCardSizeValue.Text = $"{(int)width} × {(int)(width * CardAspect)}";
        RebuildCards(width);
    }

    private void RebuildCards(double width)
    {
        if (_backgroundResolver is null)
        {
            return;
        }
        // 必须创建新列表实例：WinUI 检测到 ItemsSource 引用未变时不会重新渲染，
        // 这会导致导入谱面后列表不刷新（要重启才显示）。
        var cards = new List<LibraryCard>();
        foreach (var item in _libraryItems)
        {
            cards.Add(new LibraryCard(item, _backgroundResolver(item), width, width * CardAspect));
        }
        _libraryCards.Clear();
        _libraryCards.AddRange(cards);
        LibraryList.ItemsSource = cards;
        UpdateLibrarySelectionUI();
    }

    /// <summary>填充谱面库列表（背景由 backgroundResolver 提供绝对路径）。</summary>
    public void SetLibraryItems(IReadOnlyList<ChartLibraryItem> items,
        Func<ChartLibraryItem, string?> backgroundResolver)
    {
        _libraryItems = items;
        _backgroundResolver = backgroundResolver;
        RebuildCards(LibraryCardSizeSlider.Value);
    }

    /// <summary>设置关于页显示的版本文本。</summary>
    public void SetVersion(string version)
    {
        AboutVersion.Text = version;
    }

    public string SettingsStatus
    {
        get => LandingSettingsStatus.Text;
        set => LandingSettingsStatus.Text = value;
    }

    public string ConvertStatus
    {
        get => ConvertStatusText.Text;
        set => ConvertStatusText.Text = value;
    }

    public string ResourcePackName
    {
        get => StartResourceFileName.Text;
        set => StartResourceFileName.Text = value;
    }

    public string DebugStatus
    {
        get => DebugStatusText.Text;
        set => DebugStatusText.Text = value;
    }

    public ListView SkinListView => SkinList;

    public string SkinPreview
    {
        set => SkinPreviewInfo.Text = value;
    }

    public string SkinDescriptionText
    {
        set => SkinDescription.Text = value;
    }

    /// <summary>是否处于谱面库多选模式。</summary>
    public bool IsMultiSelect { get; private set; }

    /// <summary>BPM 计算器视图，供主窗口接线（文件选择与写回谱面）。</summary>
    public BpmCalculatorView BpmView => BpmPanel;

    /// <summary>
    /// 导航页映射：标签 →（面板、导航项、是否全宽）。
    /// 面板显隐、页面宽度、导航项选中都由这一份表驱动，避免多处判断是否一致。
    /// </summary>
    private sealed record PageEntry(UIElement Panel, SidebarItemView NavItem, bool Stretch);

    private IReadOnlyDictionary<string, PageEntry> BuildPages() => new Dictionary<string, PageEntry>
    {
        [NavTags.Home] = new(HomePanel, NavHome, false),
        [NavTags.Library] = new(LibraryPanel, NavLibrary, true),
        [NavTags.New] = new(StartPanel, NavStart, true),
        [NavTags.Render] = new(RenderPanel, NavRender, false),
        [NavTags.Bpm] = new(BpmPanel, NavBpm, false),
        [NavTags.Convert] = new(ConvertPanel, NavConvert, false),
        [NavTags.SettingsHome] = new(SettingsPanel, NavSettingsHome, true),
        [NavTags.SettingsAppearance] = new(SubPagePanel, NavSettingsAppearance, true),
        [NavTags.SettingsShortcuts] = new(SubPagePanel, NavSettingsShortcuts, true),
        [NavTags.SettingsLibrary] = new(SubPagePanel, NavSettingsLibrary, true),
        [NavTags.SettingsEditor] = new(SubPagePanel, NavSettingsEditor, true),
        [NavTags.SettingsRender] = new(SubPagePanel, NavSettingsRender, true),
        [NavTags.SettingsAudio] = new(SubPagePanel, NavSettingsAudio, true),
        [NavTags.SettingsStability] = new(SubPagePanel, NavSettingsStability, true),
        [NavTags.SettingsNotify] = new(SubPagePanel, NavSettingsNotify, true),
        [NavTags.SettingsUpdate] = new(SubPagePanel, NavSettingsUpdate, true),
        [NavTags.About] = new(AboutPanel, NavAbout, false),
        [NavTags.HelpHome] = new(HelpPanel, NavHelpHome, true),
        [NavTags.HelpLibrary] = new(SubPagePanel, NavHelpLibrary, true),
        [NavTags.HelpEditor] = new(SubPagePanel, NavHelpEditor, true),
        [NavTags.HelpRender] = new(SubPagePanel, NavHelpRender, true),
        [NavTags.HelpAudio] = new(SubPagePanel, NavHelpAudio, true),
        [NavTags.Debug] = new(DebugPanel, NavDebug, false),
    };

    /// <summary>子页面标题与说明。</summary>
    private static readonly Dictionary<string, (string Title, string Description)> SubPageInfo = new()
    {
        [NavTags.SettingsAppearance] = ("外观与个性化", "调整界面主题、颜色与显示偏好。相关选项将在后续版本完善。"),
        [NavTags.SettingsShortcuts] = ("快捷键", "管理键盘快捷键。相关选项将在后续版本完善。"),
        [NavTags.SettingsLibrary] = ("谱面库首选项", "管理谱面库的导入、排序与显示方式。相关选项将在后续版本完善。"),
        [NavTags.SettingsEditor] = ("编辑器首选项", "调整编辑器网格、吸附与默认工具。相关选项将在后续版本完善。"),
        [NavTags.SettingsRender] = ("渲染首选项", "调整实时预览的分辨率与画面效果。相关选项将在后续版本完善。"),
        [NavTags.SettingsAudio] = ("音频", "管理音频设备与输出设置。相关选项将在后续版本完善。"),
        [NavTags.SettingsStability] = ("性能、纠错与稳定性", "查看工程校验结果与兼容性提示。相关选项将在后续版本完善。"),
        [NavTags.SettingsNotify] = ("消息与提醒", "管理提示与通知的显示方式。相关选项将在后续版本完善。"),
        [NavTags.SettingsUpdate] = ("检查更新", "查看当前版本与最新版本信息。相关功能将在后续版本完善。"),
        [NavTags.HelpLibrary] = ("谱面库", "谱面库支持导入 .pez/.zip 谱面并自动转换为 .pezp 工程，双击条目即可打开编辑。"),
        [NavTags.HelpEditor] = ("编辑器", "编辑器中可编辑音符、判定线事件与噪域，修改会随保存写入工程。"),
        [NavTags.HelpRender] = ("渲染", "渲染页可导出谱面画面；实时预览会同步显示音符与噪域效果。"),
        [NavTags.HelpAudio] = ("音频", "导入音频后会自动分析波形、时长与 BPM，可在新建页设置主音频与其他音频。"),
    };

    /// <summary>直接显示指定页面；未知标签回退到开始首页。</summary>
    private string _currentTag = NavTags.Home;

    public void Select(string tag)
    {
        var pages = BuildPages();
        foreach (var entry in pages.Values)
        {
            entry.Panel.Visibility = Visibility.Collapsed;
        }

        if (!pages.TryGetValue(tag, out var selected))
        {
            tag = NavTags.Home;
            selected = pages[tag];
        }
        _currentTag = tag;
        selected.Panel.Visibility = Visibility.Visible;

        // 主页标题也遵循【父名（灰）· 子项名（白）】规则。
        if (tag == NavTags.HelpHome)
        {
            SetTitledText(HelpHomeTitle, tag, "帮助主页");
        }
        else if (tag == NavTags.SettingsHome)
        {
            SetTitledText(SettingsHomeTitle, tag, "设置主页");
        }
        // 页面切换淡入动画（动画失败不影响页面显示）。
        try
        {
            var fade = new Microsoft.UI.Xaml.Media.Animation.FadeInThemeAnimation();
            Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(fade, selected.Panel);
            var storyboard = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
            storyboard.Children.Add(fade);
            storyboard.Begin();
        }
        catch
        {
            // 忽略动画异常。
        }

        if (SubPageInfo.TryGetValue(tag, out var info))
        {
            SetSubPageTitle(tag, info.Title);
        }

        // 设置子页内容：按当前标签动态生成卡片。
        BuildSettingsPage(tag);

        // 自定义侧栏无原生展开逻辑，直接同步展开状态与选中高亮。
        ApplyExpansion(tag);
        UpdateSelectionVisual(tag);

        ContentRoot.MaxWidth = selected.Stretch ? double.PositiveInfinity : 1000;
        ContentRoot.HorizontalAlignment = selected.Stretch
            ? HorizontalAlignment.Stretch
            : HorizontalAlignment.Left;

        if (tag != NavTags.Library && IsMultiSelect)
        {
            ExitMultiSelect();
        }
    }

    /// <summary>
    /// 设置子页标题格式：【父名 · 子项名】，父名灰色、子项名白色。
    /// 该规则适用于所有可展开列表的子页。
    /// </summary>
    private void SetSubPageTitle(string tag, string childTitle) =>
        SetTitledText(SubPageTitle, tag, childTitle);

    private void SetTitledText(Microsoft.UI.Xaml.Controls.TextBlock target, string tag, string childTitle)
    {
        var parent = tag.StartsWith("settings-", StringComparison.Ordinal) ? "设置"
            : tag.StartsWith("help-", StringComparison.Ordinal) ? "帮助" : string.Empty;
        target.Inlines.Clear();
        if (!string.IsNullOrEmpty(parent))
        {
            target.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
            {
                Text = parent + " · ",
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextSecondaryBrush"],
            });
        }
        target.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
        {
            Text = childTitle,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextPrimaryBrush"],
        });
    }

    /// <summary>同步菜单项选中高亮（只高亮当前页面对应的项）。</summary>
    private void UpdateSelectionVisual(string tag)
    {
        foreach (var item in AllSidebarItems())
        {
            item.IsSelectedVisual = item.ItemTag == tag;
        }
    }

    private IEnumerable<SidebarItemView> AllSidebarItems()
    {
        return new[]
        {
            NavHome, NavLibrary, NavStart, NavRender, NavBpm, NavConvert,
            NavExit, NavAbout, NavHelp, NavHelpHome, NavHelpLibrary, NavHelpEditor,
            NavHelpRender, NavHelpAudio, NavSettings, NavSettingsHome, NavSettingsAppearance,
            NavSettingsShortcuts, NavSettingsLibrary, NavSettingsEditor, NavSettingsRender, NavSettingsAudio,
            NavSettingsStability, NavSettingsNotify, NavSettingsUpdate, NavDebug,
        };
    }

    private Group _expandedGroup = Group.None;
    private enum Group { None, Settings, Help }

    /// <summary>展开状态：只有当前子页所属分组展开，其余折叠；非子页全部折叠。</summary>
    private void ApplyExpansion(string tag)
    {
        var group = tag.StartsWith("settings-", StringComparison.Ordinal) ? Group.Settings
            : tag.StartsWith("help-", StringComparison.Ordinal) ? Group.Help : Group.None;
        NavSettings.IsExpanded = group == Group.Settings;
        NavHelp.IsExpanded = group == Group.Help;
        SettingsChildrenScroll.Visibility = group == Group.Settings ? Visibility.Visible : Visibility.Collapsed;
        HelpChildrenScroll.Visibility = group == Group.Help ? Visibility.Visible : Visibility.Collapsed;

        // 只在分组"从折叠变为展开"时滚到顶部；列表内切换子页保持当前滚动位置。
        if (group != _expandedGroup)
        {
            if (group == Group.Settings)
            {
                SettingsChildrenScroll.ChangeView(null, 0, null, true);
            }
            else if (group == Group.Help)
            {
                HelpChildrenScroll.ChangeView(null, 0, null, true);
            }
            _expandedGroup = group;
        }
    }

    private bool _paneCompact;

    /// <summary>顶部按钮切换侧栏横向折叠（图标模式）。折叠时子列表视觉收起但页面不变。</summary>
    private void OnTogglePane(object sender, RoutedEventArgs e)
    {
        _paneCompact = !_paneCompact;
        ApplyCompactMode();
    }

    /// <summary>侧栏横向展开（供点击可展开父项时调用）。</summary>
    private void EnsurePaneExpanded()
    {
        if (!_paneCompact)
        {
            return;
        }
        _paneCompact = false;
        ApplyCompactMode();
    }

    private void ApplyCompactMode()
    {
        SidebarColumn.Width = new GridLength(_paneCompact ? 48 : 248);
        // 折叠/展开图标保持不变，避免横向位移错觉。
        foreach (var item in AllSidebarItems())
        {
            item.IsCompact = _paneCompact;
            item.IsSelectedVisual = false;
        }
        // 折叠时若当前页面属于某个分组，在该父项旁显示选中竖线。
        if (_paneCompact)
        {
            if (_currentTag.StartsWith("settings-", StringComparison.Ordinal))
            {
                NavSettings.IsSelectedVisual = true;
            }
            else if (_currentTag.StartsWith("help-", StringComparison.Ordinal))
            {
                NavHelp.IsSelectedVisual = true;
            }
            else
            {
                UpdateSelectionVisual(_currentTag);
            }
        }
        else
        {
            UpdateSelectionVisual(_currentTag);
        }
        // 折叠时子列表视觉收起，但 IsExpanded 与当前页面保持不变。
        SettingsChildrenScroll.Visibility = !_paneCompact && NavSettings.IsExpanded ? Visibility.Visible : Visibility.Collapsed;
        HelpChildrenScroll.Visibility = !_paneCompact && NavHelp.IsExpanded ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>设置主页分类卡片点击：跳转到对应设置子页。</summary>
    private void OnSettingsHomeCardTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.Tag is string tag && !string.IsNullOrEmpty(tag))
        {
            Select(tag);
        }
    }

    // ---------------------------------------------------------------- 设置页（数据驱动）

    /// <summary>一张分类卡片的标题 + 若干设置项。</summary>
    private sealed record SettingGroup(string Title, SettingSpec[] Items);

    /// <summary>设置子页在侧栏中的顺序，另请参阅链接一律按此顺序显示。</summary>
    private static readonly string[] SettingsPageOrder =
    [
        NavTags.SettingsHome, NavTags.SettingsAppearance, NavTags.SettingsLibrary,
        NavTags.SettingsEditor, NavTags.SettingsRender, NavTags.SettingsShortcuts,
        NavTags.SettingsAudio, NavTags.SettingsStability,
        NavTags.SettingsNotify, NavTags.SettingsUpdate,
    ];

    /// <summary>
    /// 构建"另请参阅"卡片：不属于任何子分类，位于大标题下方。
    /// 仅当该页面配置了相关链接时显示；链接显示顺序始终按侧栏设置列表顺序，
    /// 与配置时给定的顺序无关。
    /// </summary>
    private void BuildSeeAlso(string tag)
    {
        SeeAlsoContent.Children.Clear();

        // 每页配置的跳转目标（顺序无关，下面统一排序）。
        string[] targets = tag switch
        {
            NavTags.SettingsAppearance => [NavTags.SettingsStability],
            NavTags.SettingsLibrary => [NavTags.SettingsStability],
            NavTags.SettingsEditor =>
            [
                NavTags.SettingsStability,
                NavTags.SettingsShortcuts, NavTags.SettingsAudio,
            ],
            _ => [],
        };
        if (targets.Length == 0)
        {
            SeeAlsoCard.Visibility = Visibility.Collapsed;
            return;
        }

        SeeAlsoCard.Visibility = Visibility.Visible;
        SeeAlsoContent.Children.Add(new TextBlock
        {
            Text = "另请参阅",
            FontSize = 14,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextPrimaryBrush"],
            VerticalAlignment = VerticalAlignment.Center,
        });

        // 按侧栏顺序排序并去重。
        var ordered = SettingsPageOrder.Where(targets.Contains).ToArray();
        foreach (var target in ordered)
        {
            var label = SubPageInfo.TryGetValue(target, out var info) ? info.Title : target;
            var link = new HyperlinkButton
            {
                Content = label,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0),
            };
            link.Click += (_, _) => Select(target);
            SeeAlsoContent.Children.Add(link);
        }
    }

    /// <summary>按当前设置标签生成卡片。仅控件逻辑，不接入实际应用效果。</summary>
    private void BuildSettingsPage(string tag)
    {
        SettingsDynamicHost.Children.Clear();
        BuildSeeAlso(tag);

        var groups = tag switch
        {
            NavTags.SettingsAppearance => AppearanceGroups(),
            NavTags.SettingsLibrary => LibraryGroups(),
            NavTags.SettingsEditor => EditorGroups(),
            _ => [],
        };
        if (groups.Length == 0)
        {
            return;
        }
        SettingsDynamicHost.Visibility = Visibility.Visible;

        foreach (var group in groups)
        {
            foreach (var spec in group.Items)
            {
                if (SettingIndices.TryGetValue(spec.Key, out var label))
                {
                    spec.DisplayIndex = label;
                }
                spec.ImplementationStatus = SettingStatusMap.TryGetValue(spec.Key, out var status)
                    ? status
                    : "未完成";
            }
            SettingsDynamicHost.Children.Add(new TextBlock
            {
                Text = group.Title,
                Style = (Style)Application.Current.Resources["SettingsCategoryStyle"],
            });
            var groupHost = new StackPanel();
            var groupBuilder = new SettingsPageBuilder(groupHost, group.Items);
            groupBuilder.Build();
            SettingsDynamicHost.Children.Add(groupHost);
        }
    }

    /// <summary>各设置项的实现状态；未列出者视为未完成（调试展示用）。</summary>
    private static readonly Dictionary<string, string> SettingStatusMap = new(StringComparer.Ordinal)
    {
        // 已完成（逻辑已接入实际效果）
        ["appearance.skin-manager"] = "已完成",
        ["library.import-mode"] = "已完成",
        ["library.open-location"] = "已完成",
        ["library.export-all"] = "已完成",
        ["library.list-links"] = "已完成",
        ["library.clean-links"] = "已完成",
        ["library.remove-copied"] = "已完成",
        ["library.change-location"] = "已完成",
        ["library.card-size"] = "已完成",
        ["library.delete-mode"] = "已完成",
        ["library.delete-linked"] = "已完成",
        ["editor.save-overwrite-link"] = "已完成",
        // 进行中（部分逻辑已接入）
        ["editor.auto-save"] = "进行中",
        ["editor.save-timing"] = "进行中",
        ["editor.save-interval"] = "进行中",
        ["editor.save-target"] = "进行中",
    };

    /// <summary>
    /// 切换主界面内容区背景透明（云母启用时透出系统背景，关闭时恢复纯色）。
    /// </summary>
    public void SetBackdropTransparent(bool transparent)
    {
        var background = transparent
            ? (Brush)new SolidColorBrush(Microsoft.UI.Colors.Transparent)
            : (Brush)Application.Current.Resources["AppBackgroundBrush"];
        Sidebar.Background = background;
        ContentArea.Background = background;
    }

    /// <summary>
    /// 收集所有设置项的默认值（Slider 用 SliderDefault 数值），供启动时一次性初始化配置文件。
    /// </summary>
    public Dictionary<string, string> CollectDefaultValues()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var spec in AppearanceGroups().Concat(LibraryGroups()).Concat(EditorGroups())
                     .SelectMany(group => group.Items))
        {
            var defaultValue = spec.Kind == SettingKind.Slider
                ? spec.SliderDefault.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : spec.Default;
            result[spec.Key] = defaultValue;
        }
        return result;
    }

    private Dictionary<string, string>? _settingIndices;

    /// <summary>所有设置项的绝对标号，按页面固定顺序编号（S001 起）。</summary>
    private Dictionary<string, string> SettingIndices => _settingIndices ??=
        AppearanceGroups().Concat(LibraryGroups()).Concat(EditorGroups())
            .SelectMany(group => group.Items)
            .Select((spec, index) => (spec.Key, Label: $"S{index + 1:D3}"))
            .ToDictionary(pair => pair.Key, pair => pair.Label, StringComparer.Ordinal);

    private SettingGroup[] AppearanceGroups() =>
    [
        new("外观与个性化",
        [
            new SettingSpec
            {
                Key = "appearance.translucent", Title = "窗口背景半透明",
                Description = "启用后主界面使用云母（Mica）半透明背景，仅支持 Windows 11 及以上。",
                Kind = SettingKind.Toggle, Default = "开",
            },
            new SettingSpec
            {
                Key = "appearance.translucent.background-opacity",
                Title = "背景透明度",
                Description = "数值越大，主界面背景越透明、云母壁纸越明显。",
                Kind = SettingKind.Slider, SliderMin = 0, SliderMax = 100, SliderDefault = 100,
                DependsOnKey = "appearance.translucent", DependsOnValue = "开",
            },
            new SettingSpec
            {
                Key = "appearance.translucent.card-opacity",
                Title = "卡片透明度",
                Description = "数值越大，卡片越透明。",
                Kind = SettingKind.Slider, SliderMin = 0, SliderMax = 100, SliderDefault = 55,
                DependsOnKey = "appearance.translucent", DependsOnValue = "开",
            },
            new SettingSpec
            {
                Key = "appearance.accent-source", Title = "强调色来源",
                Description = "选择界面强调色的来源。",
                Kind = SettingKind.Combo, Options = ["系统主题色", "自定义"], Default = "系统主题色",
            },
            new SettingSpec
            {
                Key = "appearance.custom-color", Title = "自定义",
                Description = "打开系统选色器选择自定义强调色。",
                Kind = SettingKind.Action,
                DependsOnKey = "appearance.accent-source", DependsOnValue = "自定义",
                OnPopup = ShowColorPicker,
            },
            new SettingSpec
            {
                Key = "appearance.animation", Title = "界面动画",
                Description = "页面切换时播放淡入动画。",
                Kind = SettingKind.Toggle, Default = "开",
            },
            new SettingSpec
            {
                Key = "appearance.theme", Title = "主题",
                Description = "选择应用的显示主题。",
                Kind = SettingKind.Combo, Options = ["深色", "浅色", "跟随系统"], Default = "深色",
            },
        ]),
        new("资源包管理",
        [
            new SettingSpec
            {
                Key = "appearance.skin-manager", Title = "资源包管理",
                Description = "导入、应用或删除音符资源包。",
                Kind = SettingKind.Action, OnPopup = ShowSkinManager,
            },
        ]),
    ];

    private SettingGroup[] LibraryGroups() =>
    [
        new("文件",
        [
            new SettingSpec
            {
                Key = "library.import-mode", Title = "导入.pezp谱面工程文件时",
                Description = "仅对 .pezp 工程生效；.pez/.zip 谱面包一律转为 .pezp 直接存库，不链接。",
                Kind = SettingKind.Combo,
                Options =
                [
                    "仅链接到该谱面", "复制一份到谱面库存储并链接", "复制一份但不链接", "每次都询问",
                ],
                Default = "复制一份到谱面库存储并链接",
            },
            new SettingSpec
            {
                Key = "library.double-click", Title = "双击卡片进入编辑",
                Kind = SettingKind.Toggle, Default = "开",
            },
            new SettingSpec
            {
                Key = "library.open-location", Title = "打开谱面库所在位置",
                Description = "在系统资源管理器中打开谱面库文件夹。",
                Kind = SettingKind.Action, OnPopup = OpenLibraryLocationRequested,
            },
            new SettingSpec
            {
                Key = "library.export-all", Title = "导出整个谱面库",
                Description = "把整个谱面库文件夹打包到指定位置。",
                Kind = SettingKind.Action, OnPopup = ExportWholeLibraryRequested,
            },
            new SettingSpec
            {
                Key = "library.list-links", Title = "列出当前所有谱面链接列表",
                Description = "查看哪些条目包含链接及其源路径。",
                Kind = SettingKind.Action, OnPopup = ListLibraryLinksRequested,
            },
            new SettingSpec
            {
                Key = "library.clean-links", Title = "清理失效的谱面链接",
                Description = "处理源路径已不存在的链接。",
                Kind = SettingKind.Action, OnPopup = CleanInvalidLinksRequested,
            },
            new SettingSpec
            {
                Key = "library.remove-copied", Title = "删除谱面库中所有导入时复制的谱面",
                Description = "删除库内副本，保留链接（改为仅链接）。",
                Kind = SettingKind.Action, OnPopup = RemoveCopiedChartsRequested,
            },
            new SettingSpec
            {
                Key = "library.change-location", Title = "更改谱面库位置",
                Description = CurrentLibraryLocationDescription(),
                Kind = SettingKind.Action, OnPopup = ChangeLibraryLocationRequested,
            },
            new SettingSpec
            {
                Key = "library.delete-mode", Title = "删除谱面库中文件时",
                Kind = SettingKind.Combo,
                Options = ["移动到回收站（若可能）", "直接删除", "软删除（不显示该谱面）"],
                Default = "移动到回收站（若可能）",
            },
            new SettingSpec
            {
                Key = "library.delete-linked", Title = "同时删除链接的谱面（若可能）",
                Kind = SettingKind.Toggle, Default = "关",
                DependsOnKey = "library.delete-mode",
                DependsOnValues = ["移动到回收站（若可能）", "直接删除"],
            },
        ]),
        new("查看与外观",
        [
            new SettingSpec
            {
                Key = "library.card-size", Title = "谱面库卡片大小",
                Description = "调节谱面库宫格中每张卡片的尺寸。",
                Kind = SettingKind.Slider, SliderMin = 200, SliderMax = 520, SliderDefault = 210,
                SliderFormat = v => $"{v:0} × {v * 150.0 / 210.0:0}",
            },
            new SettingSpec
            {
                Key = "library.sort", Title = "排序方式",
                Description = "选择谱面库的排序字段。",
                Kind = SettingKind.Combo,
                Options = ["名称", "修改日期", "大小", "时长", "物量", "判定线量", "噪域量"],
                Default = "修改日期",
            },
            new SettingSpec
            {
                Key = "library.sort-order", Title = "排序方向",
                Description = "升序或降序。",
                Kind = SettingKind.Combo, Options = ["升序", "降序"], Default = "降序",
            },
            new SettingSpec
            {
                Key = "library.remember-sort", Title = "根据上次程序关闭时的样式更改排序方式",
                Description = "记住上次关闭时的排序设置。",
                Kind = SettingKind.Toggle, Default = "开",
            },
        ]),
    ];

    private SettingGroup[] EditorGroups() =>
    [
        new("文件",
        [
            new SettingSpec
            {
                Key = "editor.auto-save", Title = "自动保存",
                Kind = SettingKind.Toggle, Default = "开",
            },
            new SettingSpec
            {
                Key = "editor.save-timing", Title = "选择程序应该在何时保存你的修改",
                Description = "固定时间间隔或立即保存。",
                Kind = SettingKind.Combo, Options = ["固定时间间隔", "立即"], Default = "立即",
                DependsOnKey = "editor.auto-save", DependsOnValue = "开",
            },
            new SettingSpec
            {
                Key = "editor.save-interval", Title = "时间间隔",
                Kind = SettingKind.Slider, SliderMin = 1, SliderMax = 60, SliderDefault = 5,
                SliderSuffix = "分钟",
                DependsOnKey = "editor.save-timing", DependsOnValue = "固定时间间隔",
            },
            new SettingSpec
            {
                Key = "editor.save-target", Title = "保存对象",
                Kind = SettingKind.Combo, Options = ["当前谱面", "所有打开的谱面"], Default = "当前谱面",
                DependsOnKey = "editor.save-timing", DependsOnValue = "固定时间间隔",
            },
            new SettingSpec
            {
                Key = "editor.save-overwrite-link", Title = "自动保存覆盖导入时“复制并链接”的谱面原文件（若为pezp）",
                Kind = SettingKind.Toggle, Default = "开",
                DependsOnKey = "editor.auto-save", DependsOnValue = "开",
            },
        ]),
        new("视图",
        [
            new SettingSpec
            {
                Key = "editor.workspace", Title = "工作区形态",
                Kind = SettingKind.Combo,
                Options = ["双栏", "单栏"], Default = "双栏",
            },
            new SettingSpec
            {
                Key = "editor.workspace.left", Title = "左区",
                Kind = SettingKind.Combo,
                Options = ["音符", "判定线事件", "噪域", "音乐"], Default = "音符",
                DependsOnKey = "editor.workspace", DependsOnValue = "双栏",
            },
            new SettingSpec
            {
                Key = "editor.workspace.right", Title = "右区",
                Kind = SettingKind.Combo,
                Options = ["音符", "判定线事件", "噪域", "音乐"], Default = "判定线事件",
                DependsOnKey = "editor.workspace", DependsOnValue = "双栏",
            },
            new SettingSpec
            {
                Key = "editor.workspace.single", Title = "设置工作区为",
                Kind = SettingKind.Combo,
                Options = ["音符", "判定线事件", "噪域", "音乐"], Default = "音符",
                DependsOnKey = "editor.workspace", DependsOnValue = "单栏",
            },
            new SettingSpec
            {
                Key = "editor.show-preview", Title = "工作区后方显示实时预览",
                Description = "关闭后仍然可以弹出独立窗口。",
                Kind = SettingKind.Toggle, Default = "开",
            },
            new SettingSpec
            {
                Key = "editor.preview-brightness", Title = "实时预览亮度",
                Kind = SettingKind.Slider, SliderMin = 0, SliderMax = 100, SliderDefault = 50,
                DependsOnKey = "editor.show-preview", DependsOnValue = "开",
            },
            new SettingSpec
            {
                Key = "editor.show-background", Title = "工作区后方显示谱面背景",
                Kind = SettingKind.Toggle, Default = "开",
            },
            new SettingSpec
            {
                Key = "editor.background-brightness", Title = "背景亮度",
                Kind = SettingKind.Slider, SliderMin = 0, SliderMax = 100, SliderDefault = 50,
                DependsOnKey = "editor.show-background", DependsOnValue = "开",
            },
            new SettingSpec
            {
                Key = "editor.remember-view", Title = "编辑器记忆上次关闭该谱面时的“视图”设置",
                Kind = SettingKind.Toggle, Default = "开",
            },
        ]),
        new("实时预览",
        [
            new SettingSpec
            {
                Key = "editor.remember-preview",
                Title = "编辑器记忆上次关闭该谱面时的“实时预览”设置",
                Kind = SettingKind.Toggle, Default = "开",
            },
            new SettingSpec { Key = "editor.show-line", Title = "显示线号", Kind = SettingKind.Toggle, Default = "开" },
            new SettingSpec { Key = "editor.show-game-ui", Title = "显示游戏界面", Kind = SettingKind.Toggle, Default = "开" },
            new SettingSpec { Key = "editor.hit-fx", Title = "打击特效", Kind = SettingKind.Toggle, Default = "开" },
            new SettingSpec { Key = "editor.line-color", Title = "普通判定线颜色", Kind = SettingKind.Combo, Options = ["白", "金"], Default = "白" },
            new SettingSpec { Key = "editor.current-line-emphasis", Title = "当前判定线颜色强调", Kind = SettingKind.Toggle, Default = "开" },
            new SettingSpec { Key = "editor.current-line-direction", Title = "当前判定线方向指示", Kind = SettingKind.Toggle, Default = "开" },
        ]),
        new("杂项",
        [
            new SettingSpec { Key = "editor.show-tip", Title = "右下角展示Tip", Kind = SettingKind.Toggle, Default = "开" },
            new SettingSpec
            {
                Key = "editor.scroll-mode", Title = "鼠标滚轮滚动速度",
                Kind = SettingKind.Combo, Options = ["一次一根横线", "自定义"], Default = "自定义",
            },
            new SettingSpec
            {
                Key = "editor.scroll-speed", Title = "滚动速度",
                Kind = SettingKind.Slider, SliderMin = 1, SliderMax = 10, SliderDefault = 5,
                DependsOnKey = "editor.scroll-mode", DependsOnValue = "自定义",
            },
            new SettingSpec
            {
                Key = "editor.scroll-by-rate", Title = "根据播放倍速调整鼠标滚动速度",
                Kind = SettingKind.Toggle, Default = "开",
                DependsOnKey = "editor.scroll-mode", DependsOnValue = "自定义",
            },
        ]),
    ];

    private async void ShowColorPicker()
    {
        // async void 无调用方等待：异常必须就地捕获，否则会终止进程。
        try
        {
            var dialog = SettingDialogs.CreateColorPicker();
            dialog.XamlRoot = XamlRoot;
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"颜色选择器打开失败: {ex}");
        }
    }

    private static string CurrentLibraryLocationDescription()
    {
        var root = App.LandingWindow?.SharedLibrary.Root;
        return string.IsNullOrWhiteSpace(root)
            ? "谱面库位置为空，无法进行任何谱面文件操作。请先设置谱面库位置。"
            : $"当前位置：{root}";
    }

    private void OpenLibraryLocationRequested() => LibraryOpenLocationRequested?.Invoke(this, EventArgs.Empty);
    private void ExportWholeLibraryRequested() => LibraryExportAllRequested?.Invoke(this, EventArgs.Empty);
    private void ListLibraryLinksRequested() => LibraryListLinksRequested?.Invoke(this, EventArgs.Empty);
    private void CleanInvalidLinksRequested() => LibraryCleanLinksRequested?.Invoke(this, EventArgs.Empty);
    private void RemoveCopiedChartsRequested() => LibraryRemoveCopiedRequested?.Invoke(this, EventArgs.Empty);
    private void ChangeLibraryLocationRequested() => LibraryChangeLocationRequested?.Invoke(this, EventArgs.Empty);

    private async void ShowSkinManager()
    {
        try
        {
            var skins = App.LandingWindow is null
                ? []
                : App.LandingWindow.SharedSkins.Skins.Select(s => $"{s.Info.Name} · {s.Info.Author}").ToList();
            var dialog = SettingDialogs.CreateSkinManager(
                skins,
                () => ImportSkinRequested?.Invoke(this, EventArgs.Empty),
                () => ApplySkinRequested?.Invoke(this, EventArgs.Empty),
                () => DeleteSkinRequested?.Invoke(this, EventArgs.Empty));
            dialog.XamlRoot = XamlRoot;
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"资源包管理窗口打开失败: {ex}");
        }
    }

    /// <summary>菜单项点击：父项展开并切首子页，普通项直接切换页面。</summary>
    private void OnSidebarItemClicked(object sender, EventArgs e)
    {
        if (sender is not SidebarItemView item)
        {
            return;
        }
        if (ReferenceEquals(item, NavSettings))
        {
            if (_paneCompact)
            {
                // 折叠状态下点击父项：横向展开并恢复该组子列表，不切换页面。
                EnsurePaneExpanded();
                SettingsChildrenScroll.Visibility = Visibility.Visible;
                NavSettings.IsExpanded = true;
                NavHelp.IsExpanded = false;
                HelpChildrenScroll.Visibility = Visibility.Collapsed;
                return;
            }
            NavSettings.IsExpanded = !NavSettings.IsExpanded;
            if (NavSettings.IsExpanded)
            {
                NavHelp.IsExpanded = false;
                HelpChildrenScroll.Visibility = Visibility.Collapsed;
                SettingsChildrenScroll.Visibility = Visibility.Visible;
                Select(NavTags.SettingsHome);
            }
            return;
        }
        if (ReferenceEquals(item, NavHelp))
        {
            if (_paneCompact)
            {
                EnsurePaneExpanded();
                HelpChildrenScroll.Visibility = Visibility.Visible;
                NavHelp.IsExpanded = true;
                NavSettings.IsExpanded = false;
                SettingsChildrenScroll.Visibility = Visibility.Collapsed;
                return;
            }
            NavHelp.IsExpanded = !NavHelp.IsExpanded;
            if (NavHelp.IsExpanded)
            {
                NavSettings.IsExpanded = false;
                SettingsChildrenScroll.Visibility = Visibility.Collapsed;
                HelpChildrenScroll.Visibility = Visibility.Visible;
                Select(NavTags.HelpHome);
            }
            return;
        }

        var tag = item.ItemTag;
        if (string.IsNullOrEmpty(tag))
        {
            return;
        }
        if (tag == NavTags.Exit)
        {
            ExitRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (tag == NavTags.DevEditor)
        {
            DevEditorRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (tag.StartsWith("settings-", StringComparison.Ordinal))
        {
            SettingsRequested?.Invoke(this, EventArgs.Empty);
        }
        Select(tag);
    }

    // ---------------------------------------------------------------- 谱面库多选

    private void OnLibraryMultiSelectClick(object sender, RoutedEventArgs e) => EnterMultiSelect();

    private void OnLibraryCancelMultiSelectClick(object sender, RoutedEventArgs e) => ExitMultiSelect();

    private void EnterMultiSelect()
    {
        if (IsMultiSelect)
        {
            return;
        }
        IsMultiSelect = true;
        LibraryList.SelectionMode = ListViewSelectionMode.Multiple;
        UpdateLibrarySelectionUI();
    }

    private void ExitMultiSelect()
    {
        // 必须在 Multiple 模式下先清空选中项，再切回 Single，
        // 否则 WinUI 的 SelectedItems 集合会因模式切换进入无效状态而抛 COMException。
        try
        {
            if (LibraryList.SelectionMode == ListViewSelectionMode.Multiple)
            {
                LibraryList.SelectedItems.Clear();
            }
        }
        catch
        {
            // 忽略清空异常，继续退出多选。
        }
        IsMultiSelect = false;
        LibraryList.SelectionMode = ListViewSelectionMode.Single;
        UpdateLibrarySelectionUI();
    }

    private void UpdateLibrarySelectionUI()
    {
        LibraryMultiSelectButton.Visibility = IsMultiSelect ? Visibility.Collapsed : Visibility.Visible;
        LibraryCancelMultiSelectButton.Visibility = IsMultiSelect ? Visibility.Visible : Visibility.Collapsed;
        // 导出逻辑待定，暂禁用导出功能。
        LibraryExportButton.IsEnabled = false;
        LibraryExportButton.Content = IsMultiSelect
            ? $"导出选中 ({LibraryList.SelectedItems.Count})"
            : "导出选中";
        var selected = LibraryList.SelectedItems.Count;
        LibraryDeleteButton.IsEnabled = selected > 0;
        LibraryDeleteButton.Content = IsMultiSelect ? $"删除选中 ({selected})" : "删除";
    }

    /// <summary>
    /// 容器生成时：卡片铺满格子（Padding=0），间隔放在容器外（Margin），
    /// 这样悬停白边只贴合卡片区域，不会出现在间隔空白处。
    /// </summary>
    private void OnLibraryContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        args.ItemContainer.Padding = new Thickness(0);
        args.ItemContainer.Margin = new Thickness(5);
        args.ItemContainer.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        args.ItemContainer.VerticalContentAlignment = VerticalAlignment.Stretch;
    }

    private void OnLibrarySelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateLibrarySelectionUI();

    /// <summary>双击谱面卡片进入编辑（多选模式下不触发）。</summary>
    private void OnLibraryDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (IsMultiSelect)
        {
            return;
        }

        // 从命中测试的原始元素向上找 DataContext 为 LibraryCard 的控件。
        FrameworkElement? element = e.OriginalSource as FrameworkElement;
        while (element is not null && element.DataContext is not LibraryCard)
        {
            element = element.Parent as FrameworkElement;
        }

        var card = element?.DataContext as LibraryCard ?? LibraryList.SelectedItem as LibraryCard;
        if (card is not null)
        {
            LibraryOpenRequested?.Invoke(this, card.Item);
        }
    }

    private void OnLibraryCardSizeChanged(object sender, RoutedEventArgs e)
    {
        ApplyCardSize(LibraryCardSizeSlider.Value);
    }

    private void OnLibraryKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Ctrl+A：自动进入多选并全选；Esc：退出多选。
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(CoreVirtualKeyStates.Down);
        if (ctrl && e.Key == VirtualKey.A)
        {
            e.Handled = true;
            EnterMultiSelect();
            foreach (var card in _libraryCards)
            {
                if (!LibraryList.SelectedItems.Contains(card))
                {
                    LibraryList.SelectedItems.Add(card);
                }
            }
            UpdateLibrarySelectionUI();
        }
        else if (e.Key == VirtualKey.Escape && IsMultiSelect)
        {
            e.Handled = true;
            ExitMultiSelect();
        }
    }

    private void OnLibraryImportClick(object sender, RoutedEventArgs e) => LibraryImportRequested?.Invoke(this, EventArgs.Empty);

    private void OnConvertToPezClick(object sender, RoutedEventArgs e) => ConvertToPezRequested?.Invoke(this, EventArgs.Empty);

    private void OnConvertToPezpClick(object sender, RoutedEventArgs e) => ConvertToPezpRequested?.Invoke(this, EventArgs.Empty);

    private void OnHomeNewClick(object sender, RoutedEventArgs e) => Select(NavTags.New);

    private void OnHomeLibraryClick(object sender, RoutedEventArgs e) => Select(NavTags.Library);

    private void OnHomeConvertClick(object sender, RoutedEventArgs e) => Select(NavTags.Convert);

    private void OnHomeHelpClick(object sender, RoutedEventArgs e) => Select(NavTags.HelpHome);

    private void OnStartResourceClick(object sender, RoutedEventArgs e) => ResourcePackRequested?.Invoke(this, EventArgs.Empty);

    private void OnDebugShowSettingIndexToggled(object sender, RoutedEventArgs e)
    {
        PhiEdit.App.Services.SettingsPageBuilder.ShowDisplayIndex = DebugShowSettingIndex.IsOn;
        RebuildCurrentSettingsPage();
    }

    private void OnDebugShowStatusToggled(object sender, RoutedEventArgs e)
    {
        PhiEdit.App.Services.SettingsPageBuilder.ShowImplementationStatus = DebugShowStatus.IsOn;
        RebuildCurrentSettingsPage();
    }

    private void RebuildCurrentSettingsPage()
    {
        if (_currentTag.StartsWith("settings-", StringComparison.Ordinal) && _currentTag != NavTags.SettingsHome)
        {
            BuildSettingsPage(_currentTag);
        }
    }

    private void OnDebugWarningClick(object sender, RoutedEventArgs e) => DebugWarningRequested?.Invoke(this, EventArgs.Empty);
    private void OnDebugToastClick(object sender, RoutedEventArgs e) => DebugToastRequested?.Invoke(this, EventArgs.Empty);
    private void OnDebugErrorClick(object sender, RoutedEventArgs e) => DebugErrorRequested?.Invoke(this, EventArgs.Empty);

    private void OnDebugCreateBrokenClick(object sender, RoutedEventArgs e) => DebugCreateBrokenRequested?.Invoke(this, EventArgs.Empty);

    private void OnLibraryNewClick(object sender, RoutedEventArgs e) => LibraryNewRequested?.Invoke(this, EventArgs.Empty);

    private void OnLibraryOpenClick(object sender, RoutedEventArgs e)
    {
        if (IsMultiSelect)
        {
            return;
        }
        if ((sender as Button)?.Tag is ChartLibraryItem item)
        {
            LibraryOpenRequested?.Invoke(this, item);
        }
    }

    private void OnLibraryExportClick(object sender, RoutedEventArgs e)
    {
        var items = LibraryList.SelectedItems
            .OfType<LibraryCard>()
            .Select(card => card.Item)
            .ToList();
        if (items.Count > 0)
        {
            LibraryExportRequested?.Invoke(this, items);
        }
    }

    /// <summary>删除谱面：单选删当前项，多选删全部选中项。具体删除由主窗口按设置处理。</summary>
    private void OnLibraryDeleteClick(object sender, RoutedEventArgs e)
    {
        var items = LibraryList.SelectedItems.OfType<LibraryCard>().Select(c => c.Item).ToList();
        if (items.Count > 0)
        {
            LibraryDeleteRequested?.Invoke(this, items);
        }
    }

    private void OnStartClick(object sender, RoutedEventArgs e) => StartRequested?.Invoke(this, EventArgs.Empty);
    private void OnNewChartClick(object sender, RoutedEventArgs e) => NewChartRequested?.Invoke(this, EventArgs.Empty);
    private void OnOpenChartClick(object sender, RoutedEventArgs e) => OpenChartRequested?.Invoke(this, EventArgs.Empty);
    private void OnOpenPreviewClick(object sender, RoutedEventArgs e) => PreviewRequested?.Invoke(this, EventArgs.Empty);

    private void OnImportSkinClick(object sender, RoutedEventArgs e) => ImportSkinRequested?.Invoke(this, EventArgs.Empty);
    private void OnApplySkinClick(object sender, RoutedEventArgs e) => ApplySkinRequested?.Invoke(this, EventArgs.Empty);
    private void OnDeleteSkinClick(object sender, RoutedEventArgs e) => DeleteSkinRequested?.Invoke(this, EventArgs.Empty);
    private void OnLandingSkinSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        LandingSkinSelectionChanged?.Invoke(this, EventArgs.Empty);
}
