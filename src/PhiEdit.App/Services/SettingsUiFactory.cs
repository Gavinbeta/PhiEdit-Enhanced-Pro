using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace PhiEdit.App.Services;

/// <summary>设置控件类型。</summary>
public enum SettingKind
{
    Toggle,   // 开关（开|关）
    Combo,    // 下拉（a|b|c）
    Slider,   // 滑动条（滑动条【a~b】）d
    Action,   // 弹出式窗口（弹出）
    Info,     // 纯文本说明（无控件）
}

/// <summary>
/// 一条设置项的描述。依赖规则：父项值等于 DependsOnValue 时才显示本项，
/// 否则整张卡片隐藏（不占位、不变灰）。
/// </summary>
public sealed class SettingSpec
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public string Description { get; init; } = string.Empty;

    /// <summary>调试用绝对标号（如 S001），由页面构建时注入，显示在标题前方。</summary>
    public string DisplayIndex { get; set; } = string.Empty;

    /// <summary>调试用实现状态（已完成/进行中/未完成），由页面构建时注入。</summary>
    public string ImplementationStatus { get; set; } = string.Empty;
    public SettingKind Kind { get; init; } = SettingKind.Info;

    /// <summary>下拉选项或开关当前值文本。</summary>
    public string[] Options { get; init; } = [];
    public string Default { get; init; } = string.Empty;

    /// <summary>滑动条范围与默认值。</summary>
    public double SliderMin { get; init; }
    public double SliderMax { get; init; }
    public double SliderDefault { get; init; }

    /// <summary>滑动条右侧文本（如"分钟"或格式化委托）。</summary>
    public string SliderSuffix { get; init; } = string.Empty;
    public Func<double, string>? SliderFormat { get; init; }

    /// <summary>依赖项：父项 Key 与期望值。DependsOnValues 可指定多个允许值。</summary>
    public string? DependsOnKey { get; init; }
    public string? DependsOnValue { get; init; }
    public string[]? DependsOnValues { get; init; }

    /// <summary>弹出式窗口动作。</summary>
    public Action? OnPopup { get; init; }

}

/// <summary>
/// 数据驱动的设置卡片构建器：按 SettingSpec 生成横向长条卡片，
/// 并统一管理依赖项显隐与控件取值。
/// </summary>
public sealed class SettingsPageBuilder
{
    /// <summary>调试开关：是否在设置项标题前显示绝对标号。</summary>
    public static bool ShowDisplayIndex { get; set; }

    /// <summary>调试开关：是否在设置项标题前显示实现状态。</summary>
    public static bool ShowImplementationStatus { get; set; }

    private readonly Panel _host;
    private readonly List<SettingSpec> _specs;
    private readonly Dictionary<string, Border> _cards = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Control> _controls = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SettingSpec> _specByKey = new(StringComparer.Ordinal);
    // 每组记录父行与子行，用于在依赖显隐变化后动态决定父行是否高亮。
    private readonly List<(Border Parent, List<Border> Children)> _groups = [];

    public SettingsPageBuilder(Panel host, IEnumerable<SettingSpec> specs)
    {
        _host = host;
        _specs = specs.ToList();
        foreach (var spec in _specs)
        {
            _specByKey[spec.Key] = spec;
        }
    }

    /// <summary>生成全部卡片并应用初始依赖状态。</summary>
    public void Build()
    {
        _host.Children.Clear();
        _groups.Clear();

        // 自动按依赖关系分组：父项与其所有层级的后代归入同一视觉卡片。
        var dependentParents = _specs
            .Where(s => s.DependsOnKey is not null)
            .Select(s => s.DependsOnKey!)
            .ToHashSet(StringComparer.Ordinal);

        string RootAncestor(SettingSpec spec)
        {
            var current = spec;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            while (current.DependsOnKey is not null &&
                   _specByKey.TryGetValue(current.DependsOnKey, out var parent) &&
                   visited.Add(current.Key))
            {
                current = parent;
            }
            return current.Key;
        }

        string GroupOf(SettingSpec spec)
        {
            if (spec.DependsOnKey is not null) return RootAncestor(spec);
            if (dependentParents.Contains(spec.Key)) return spec.Key;
            return string.Empty;
        }

        // 按组切分连续片段。
        var segments = new List<List<SettingSpec>>();
        List<SettingSpec>? currentSegment = null;
        string currentGroup = string.Empty;
        foreach (var spec in _specs)
        {
            var group = GroupOf(spec);
            if (currentSegment is not null && group != string.Empty && group == currentGroup)
            {
                currentSegment.Add(spec);
            }
            else
            {
                currentSegment = [spec];
                segments.Add(currentSegment);
                currentGroup = group;
            }
        }

        foreach (var segment in segments)
        {
            if (segment.Count == 1)
            {
                var single = BuildCard(segment[0], asRow: false);
                _cards[segment[0].Key] = single;
                _host.Children.Add(single);
                continue;
            }

            // 多行为一组：外层仅负责宽度/定位，背景透明；
            // 父行自带上圆角与高亮背景（覆盖上方圆角区域），
            // 中间行无圆角，末行带下圆角，整体无缝融合为一个卡片。
            var outer = new Border
            {
                Style = (Style)Application.Current.Resources["SettingsRowStyle"],
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Margin = new Thickness(0, 0, 0, 6),
            };
            var inner = new StackPanel { Spacing = 0 };
            outer.Child = inner;

            var lastIndex = segment.Count - 1;
            var surfaceBrush = (Brush)Application.Current.Resources["MicaSurfaceAltBrush"];
            var groupRows = new List<Border>();
            Border? parentRow = null;
            for (var i = 0; i < segment.Count; i++)
            {
                var spec = segment[i];
                var row = BuildCard(spec, asRow: true);
                row.Background = surfaceBrush;
                row.CornerRadius = new CornerRadius(
                    topLeft: i == 0 ? 6 : 0,
                    topRight: i == 0 ? 6 : 0,
                    bottomLeft: i == lastIndex ? 6 : 0,
                    bottomRight: i == lastIndex ? 6 : 0);
                _cards[spec.Key] = row;
                inner.Children.Add(row);
                if (i == 0) parentRow = row; else groupRows.Add(row);
            }
            if (parentRow is not null)
            {
                _groups.Add((parentRow, groupRows));
            }
            _host.Children.Add(outer);
        }
        RefreshDependencies();
    }

    /// <summary>控件变更统一入口：写入设置存储并刷新依赖项。</summary>
    private void OnControlChanged(string key)
    {
        SettingsStore.Set(key, ValueOf(key));
        RefreshDependencies();
    }

    /// <summary>读取控件当前值：开关为"开"/"关"，下拉为选中项，滑动条为数值文本。</summary>
    private string ValueOf(string key)
    {
        if (!_controls.TryGetValue(key, out var control))
        {
            return string.Empty;
        }
        return control switch
        {
            ToggleSwitch toggle => toggle.IsOn ? "开" : "关",
            ComboBox combo => combo.SelectedItem?.ToString() ?? string.Empty,
            Slider slider => slider.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => string.Empty,
        };
    }

    /// <summary>父项变更或初次构建时刷新所有依赖项显隐。</summary>
    public void RefreshDependencies()
    {
        foreach (var spec in _specs)
        {
            if (!_cards.TryGetValue(spec.Key, out var card))
            {
                continue;
            }
            if (spec.DependsOnKey is null)
            {
                card.Visibility = Visibility.Visible;
                continue;
            }
            // 父项自身被隐藏时，子项也必须隐藏（级联）。
            var parentVisible = IsVisibleChain(spec.DependsOnKey);
            var currentValue = ValueOf(spec.DependsOnKey);
            var allowed = spec.DependsOnValues ?? (spec.DependsOnValue is null ? null : [spec.DependsOnValue]);
            var valueMatches = allowed is null || allowed.Contains(currentValue, StringComparer.Ordinal);
            card.Visibility = parentVisible && valueMatches ? Visibility.Visible : Visibility.Collapsed;
        }
        UpdateGroupHighlight();
    }

    /// <summary>仅当组内至少有一个子项可见时，父行才使用更亮背景。</summary>
    private void UpdateGroupHighlight()
    {
        var surface = (Brush)Application.Current.Resources["MicaSurfaceAltBrush"];
        var highlight = (Brush)Application.Current.Resources["SettingsParentBrush"];
        foreach (var group in _groups)
        {
            var anyChildVisible = group.Children.Any(c => c.Visibility == Visibility.Visible);
            group.Parent.Background = anyChildVisible ? highlight : surface;
        }
    }

    private bool IsVisibleChain(string key)
    {
        if (!_specByKey.TryGetValue(key, out var spec))
        {
            return true;
        }
        if (!_cards.TryGetValue(key, out var card) || card.Visibility == Visibility.Collapsed)
        {
            return false;
        }
        return spec.DependsOnKey is null || IsVisibleChain(spec.DependsOnKey);
    }

    private static Brush PrimaryBrush =>
        (Brush)Application.Current.Resources["TextPrimaryBrush"];
    private static Brush SecondaryBrush =>
        (Brush)Application.Current.Resources["TextSecondaryBrush"];

    private Border BuildCard(SettingSpec spec, bool asRow)
    {
        var isLink = spec.Kind == SettingKind.Action;
        var card = asRow
            ? new Border
            {
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Padding = new Thickness(14, 8, 14, 8),
                Tag = spec.Key,
            }
            : new Border
            {
                Style = (Style)Application.Current.Resources[isLink ? "SettingsLinkCardStyle" : "SettingsRowStyle"],
                Tag = spec.Key,
            };

        // 两列：标题+说明（拉伸） / 右侧控件（右对齐）。设置页统一舍弃图标。
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var textStack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 2,
        };
        var titleBlock = new TextBlock
        {
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
        };
        if (ShowDisplayIndex && !string.IsNullOrEmpty(spec.DisplayIndex))
        {
            titleBlock.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
            {
                Text = $"{spec.DisplayIndex}  ",
                Foreground = SecondaryBrush,
            });
        }
        if (ShowImplementationStatus && !string.IsNullOrEmpty(spec.ImplementationStatus))
        {
            var statusBrush = spec.ImplementationStatus switch
            {
                "已完成" => new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x4C, 0xAF, 0x50)),
                "进行中" => new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xFF, 0xA7, 0x26)),
                _ => SecondaryBrush,
            };
            titleBlock.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
            {
                Text = $"（{spec.ImplementationStatus}）",
                Foreground = statusBrush,
            });
        }
        titleBlock.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
        {
            Text = spec.Title,
            Foreground = PrimaryBrush,
        });
        textStack.Children.Add(titleBlock);
        if (!string.IsNullOrEmpty(spec.Description))
        {
            textStack.Children.Add(new TextBlock
            {
                Text = spec.Description,
                FontSize = 13,
                Foreground = SecondaryBrush,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        Grid.SetColumn(textStack, 0);
        grid.Children.Add(textStack);

        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        switch (spec.Kind)
        {
            case SettingKind.Toggle:
            {
                var toggle = new ToggleSwitch
                {
                    IsOn = SettingsStore.Get(spec.Key, spec.Default) == "开",
                    OnContent = "开",
                    OffContent = "关",
                    MinWidth = 0,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                toggle.Toggled += (_, _) => OnControlChanged(spec.Key);
                right.Children.Add(toggle);
                _controls[spec.Key] = toggle;
                break;
            }
            case SettingKind.Combo:
            {
                // 宽度按最长选项估算，避免中文长文本被截断。
                var longest = spec.Options.Length == 0 ? 8 : spec.Options.Max(o => o.Length);
                var combo = new ComboBox
                {
                    MinWidth = Math.Clamp(longest * 15 + 52, 140, 420),
                    MaxWidth = 420,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                foreach (var option in spec.Options)
                {
                    combo.Items.Add(option);
                }
                var initial = SettingsStore.Get(spec.Key, spec.Default);
                var index = Array.IndexOf(spec.Options, initial);
                combo.SelectedIndex = index >= 0 ? index : 0;
                combo.SelectionChanged += (_, _) => OnControlChanged(spec.Key);
                right.Children.Add(combo);
                _controls[spec.Key] = combo;
                break;
            }
            case SettingKind.Slider:
            {
                var slider = new Slider
                {
                    Minimum = spec.SliderMin,
                    Maximum = spec.SliderMax,
                    Value = SettingsStore.GetNumber(spec.Key, spec.SliderDefault),
                    Width = 220,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var value = new TextBlock
                {
                    Text = FormatSlider(spec, slider.Value),
                    FontSize = 13,
                    Foreground = SecondaryBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    Width = 36,
                    TextAlignment = TextAlignment.End,
                };
                slider.ValueChanged += (_, args) =>
                {
                    value.Text = FormatSlider(spec, args.NewValue);
                    OnControlChanged(spec.Key);
                };
                right.Children.Add(slider);
                right.Children.Add(value);
                _controls[spec.Key] = slider;
                break;
            }
            case SettingKind.Action:
            {
                // 舍弃图标，用纯文字箭头提示可弹出。
                right.Children.Add(new TextBlock
                {
                    Text = "›",
                    FontSize = 18,
                    Foreground = SecondaryBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                if (spec.OnPopup is not null)
                {
                    card.Tapped += (_, _) => spec.OnPopup();
                }
                break;
            }
        }

        card.Child = grid;
        return card;
    }

    private static string FormatSlider(SettingSpec spec, double value)
    {
        if (spec.SliderFormat is not null)
        {
            return spec.SliderFormat(value);
        }
        return string.IsNullOrEmpty(spec.SliderSuffix)
            ? value.ToString("0")
            : $"{value:0}{spec.SliderSuffix}";
    }
}
