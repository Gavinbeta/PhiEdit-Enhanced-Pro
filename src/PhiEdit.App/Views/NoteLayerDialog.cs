using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PhiEdit.Core.Charts;

namespace PhiEdit.App.Views;

/// <summary>
/// 音符层管理弹窗：命名、增删层、指派音乐、静音与显隐。
/// 只编辑 ChartDocument.NoteLayers 的副本，点完成才一次性提交，避免半完成状态。
/// </summary>
public static class NoteLayerDialog
{
    private sealed class LayerEdit
    {
        public string Name { get; set; } = string.Empty;
        public int? MusicIndex { get; set; }
        public bool MuteMusic { get; set; }
        public bool MuteHitSound { get; set; }
        public bool Visible { get; set; } = true;
        public bool IsNoiseLayer { get; set; }
    }

    /// <summary>创建弹窗。primary 回调接收提交后的层集合（已保证末层为噪域层）。</summary>
    public static ContentDialog Create(
        ChartDocument document,
        IReadOnlyList<string> musicNames,
        Action<List<NoteLayer>> onCommit)
    {
        var edits = document.NoteLayers.Select(layer => new LayerEdit
        {
            Name = layer.Name,
            MusicIndex = layer.MusicIndex,
            MuteMusic = layer.MuteMusic,
            MuteHitSound = layer.MuteHitSound,
            Visible = layer.Visible,
            IsNoiseLayer = layer.IsNoiseLayer,
        }).ToList();

        var root = new StackPanel { Spacing = 12, MinWidth = 520, MaxHeight = 560 };
        var list = new StackPanel { Spacing = 8 };
        var hint = new TextBlock
        {
            Text = "层 0 固定指派主音乐，不可改名或删除；最后一层为噪域层，只容纳噪域。",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextSecondaryBrush"],
        };
        root.Children.Add(hint);
        root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 380 });

        var addButton = new Button
        {
            Content = "+ 新增层",
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        root.Children.Add(addButton);

        void Rebuild()
        {
            list.Children.Clear();
            for (var index = 0; index < edits.Count; index++)
            {
                list.Children.Add(BuildRow(index, edits[index], musicNames, edits, Rebuild));
            }
        }
        addButton.Click += (_, _) =>
        {
            edits.Insert(edits.Count - 1, new LayerEdit { Name = $"层 {edits.Count - 1}", Visible = true });
            Rebuild();
        };
        Rebuild();

        var dialog = new ContentDialog
        {
            Title = "音符层",
            Content = root,
            PrimaryButtonText = "完成",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += (_, _) =>
        {
            var result = edits.Select(edit => new NoteLayer
            {
                Name = edit.Name.Trim(),
                MusicIndex = edit.MusicIndex,
                MuteMusic = edit.MuteMusic,
                MuteHitSound = edit.MuteHitSound,
                Visible = edit.Visible,
                IsNoiseLayer = edit.IsNoiseLayer,
            }).ToList();
            EnsureNoiseTail(result);
            onCommit(result);
        };
        return dialog;
    }

    private static UIElement BuildRow(
        int index,
        LayerEdit edit,
        IReadOnlyList<string> musicNames,
        List<LayerEdit> edits,
        Action rebuild)
    {
        var isNoise = edit.IsNoiseLayer;
        var isFirst = index == 0;
        var border = new Border
        {
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SurfaceAltBrush"],
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12),
        };
        var panel = new StackPanel { Spacing = 8 };

        var header = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
        var nameBox = new TextBox { Text = edit.Name, PlaceholderText = $"层 {index}", IsEnabled = !isFirst };
        nameBox.TextChanged += (_, _) => edit.Name = nameBox.Text;
        Grid.SetColumn(nameBox, 0);
        header.Children.Add(nameBox);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        if (!isFirst && !isNoise)
        {
            var remove = new Button { Content = "删除此层" };
            remove.Click += (_, _) =>
            {
                edits.RemoveAt(index);
                rebuild();
            };
            actions.Children.Add(remove);
        }
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        panel.Children.Add(header);

        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(new TextBlock
        {
            Text = isNoise ? "噪域层" : isFirst ? "主音乐" : "指派音乐",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (!isFirst && !isNoise)
        {
            var combo = new ComboBox { MinWidth = 150, SelectedIndex = edit.MusicIndex.HasValue ? edit.MusicIndex.Value + 1 : 0 };
            combo.Items.Add("（无）");
            foreach (var name in musicNames)
            {
                combo.Items.Add(name);
            }
            combo.SelectionChanged += (_, _) => edit.MusicIndex = combo.SelectedIndex <= 0 ? null : combo.SelectedIndex - 1;
            controls.Children.Add(combo);
        }
        controls.Children.Add(NewToggle("音乐静音", edit.MuteMusic, value => edit.MuteMusic = value));
        controls.Children.Add(NewToggle("音效静音", edit.MuteHitSound, value => edit.MuteHitSound = value));
        controls.Children.Add(NewToggle("参与渲染", edit.Visible, value => edit.Visible = value));
        panel.Children.Add(controls);
        border.Child = panel;
        return border;
    }

    private static ToggleSwitch NewToggle(string text, bool isOn, Action<bool> changed)
    {
        var toggle = new ToggleSwitch { Header = text, IsOn = isOn, MinWidth = 96 };
        toggle.Toggled += (_, _) => changed(toggle.IsOn);
        return toggle;
    }

    private static void EnsureNoiseTail(List<NoteLayer> layers)
    {
        if (layers.Count == 0)
        {
            layers.Add(new NoteLayer { Name = "默认", Visible = true });
        }
        if (layers.Count > 1 && layers[^1].IsNoiseLayer == false && layers.Any(l => l.IsNoiseLayer))
        {
            // 噪域层被删：把标志移到末层
            layers[^1].IsNoiseLayer = true;
        }
        if (!layers.Any(l => l.IsNoiseLayer))
        {
            layers.Add(new NoteLayer { Name = "噪域", IsNoiseLayer = true, Visible = true });
        }
        // 层 0 固定主音乐
        layers[0].IsNoiseLayer = false;
        layers[0].MusicIndex = null;
    }
}
