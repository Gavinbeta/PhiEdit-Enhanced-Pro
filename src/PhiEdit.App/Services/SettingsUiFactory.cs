using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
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
    public string Glyph { get; init; } = "\uE713";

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

    /// <summary>依赖项：父项 Key 与期望值。</summary>
    public string? DependsOnKey { get; init; }
    public string? DependsOnValue { get; init; }

    /// <summary>弹出式窗口动作。</summary>
    public Action? OnPopup { get; init; }

    /// <summary>
    /// 视觉分组标识：同组卡片连续排列时合并为一个整体卡片外观
    /// （中间卡片无间距、无圆角，看起来像同一个卡片的多行）。
    /// </summary>
    public string? VisualGroup { get; init; }
}

/// <summary>
/// 数据驱动的设置卡片构建器：按 SettingSpec 生成横向长条卡片，
/// 并统一管理依赖项显隐与控件取值。
/// </summary>
public sealed class SettingsPageBuilder
{
    private readonly Panel _host;
    private readonly List<SettingSpec> _specs;
    private readonly Dictionary<string, Border> _cards = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Control> _controls = new(StringComparer.Ordinal);

    public SettingsPageBuilder(Panel host, IEnumerable<SettingSpec> specs)
    {
        _host = host;
        _specs = specs.ToList();
    }

    /// <summary>生成全部卡片并应用初始依赖状态。</summary>
    public void Build()
    {
        _host.Children.Clear();
        // 自动按依赖关系分组：父项与其所有子项视为同一视觉组，
        // 避免逐条手工标记导致遗漏（所有父子层级自动融合）。
        var dependentParents = _specs
            .Where(s => s.DependsOnKey is not null)
            .Select(s => s.DependsOnKey!)
            .ToHashSet(StringComparer.Ordinal);

        var byKey = _specs.ToDictionary(s => s.Key, StringComparer.Ordinal);

        // 追溯到最顶层祖先：让父项与其所有层级的后代归入同一视觉组。
        string RootAncestor(SettingSpec spec)
        {
            var current = spec;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            while (current.DependsOnKey is not null &&
                   byKey.TryGetValue(current.DependsOnKey, out var parent) &&
                   visited.Add(current.Key))
            {
                current = parent;
            }
            return current.Key;
        }

        string GroupOf(SettingSpec spec)
        {
            if (spec.VisualGroup is not null)
            {
                return spec.VisualGroup;
            }
            if (spec.DependsOnKey is not null)
            {
                return RootAncestor(spec);
            }
            if (dependentParents.Contains(spec.Key))
            {
                return spec.Key;
            }
            return string.Empty;
        }

        string? previousGroup = null;
        foreach (var spec in _specs)
        {
            var card = BuildCard(spec);
            var group = GroupOf(spec);
            // 同组卡片紧贴前一张：用负上边距抵消前一张的下边距，视觉上融为一体。
            if (group != string.Empty && group == previousGroup)
            {
                card.Margin = new Thickness(0, -6, 0, 6);
            }
            previousGroup = group;
            _cards[spec.Key] = card;
            _host.Children.Add(card);
        }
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
            Slider slider => slider.Value.ToString("0"),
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
            var valueMatches = string.Equals(ValueOf(spec.DependsOnKey), spec.DependsOnValue, StringComparison.Ordinal);
            card.Visibility = parentVisible && valueMatches ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private bool IsVisibleChain(string key)
    {
        var spec = _specs.FirstOrDefault(s => s.Key == key);
        if (spec is null)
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

    private Border BuildCard(SettingSpec spec)
    {
        var isLink = spec.Kind == SettingKind.Action;
        var card = new Border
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
        textStack.Children.Add(new TextBlock
        {
            Text = spec.Title,
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = PrimaryBrush,
            TextWrapping = TextWrapping.Wrap,
        });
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
                    IsOn = spec.Default == "开",
                    OnContent = "开",
                    OffContent = "关",
                    VerticalAlignment = VerticalAlignment.Center,
                };
                toggle.Toggled += (_, _) => RefreshDependencies();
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
                var index = Array.IndexOf(spec.Options, spec.Default);
                combo.SelectedIndex = index >= 0 ? index : 0;
                combo.SelectionChanged += (_, _) => RefreshDependencies();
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
                    Value = spec.SliderDefault,
                    Width = 220,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var value = new TextBlock
                {
                    Text = FormatSlider(spec, slider.Value),
                    FontSize = 13,
                    Foreground = SecondaryBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                slider.ValueChanged += (_, args) => value.Text = FormatSlider(spec, args.NewValue);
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
