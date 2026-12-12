using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PhiEdit.Core.Charts;

namespace PhiEdit.App.Views;

/// <summary>
/// 音乐层管理弹窗：独立管理音乐指派与静音，与音符层/事件层/噪域无关。
/// 只编辑 ChartDocument.MusicLayers 的副本，点完成才一次性提交，避免半完成状态。
/// </summary>
public static class MusicLayerDialog
{
    private sealed class LayerEdit
    {
        public string Name { get; set; } = string.Empty;
        public int? MusicIndex { get; set; }
        public bool MuteMusic { get; set; }
        public bool MuteHitSound { get; set; }
        public bool Visible { get; set; } = true;
    }

    /// <summary>创建弹窗。musicNames 为工程中 OtherAudio 的名称列表。</summary>
    public static ContentDialog Create(
        ChartDocument document,
        IReadOnlyList<string> musicNames,
        Action<List<MusicLayer>> onCommit)
    {
        var edits = document.MusicLayers.Select(layer => new LayerEdit
        {
            Name = layer.Name,
            MusicIndex = layer.MusicIndex,
            MuteMusic = layer.MuteMusic,
            MuteHitSound = layer.MuteHitSound,
            Visible = layer.Visible,
        }).ToList();

        var root = new StackPanel { Spacing = 12, MinWidth = 520, MaxHeight = 560 };
        var list = new StackPanel { Spacing = 8 };
        var hint = new TextBlock
        {
            Text = "音乐层独立于音符层与事件层。层 0 固定为主音乐，不可删除；其余层可指派附加音乐。",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextSecondaryBrush"],
        };
        root.Children.Add(hint);
        root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 380 });

        var addButton = new Button
        {
            Content = "+ 新增音乐层",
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
            edits.Add(new LayerEdit { Name = $"音乐 {edits.Count}", Visible = true });
            Rebuild();
        };
        Rebuild();

        var dialog = new ContentDialog
        {
            Title = "音乐层管理",
            Content = root,
            PrimaryButtonText = "完成",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += (_, _) =>
        {
            var result = edits.Select(edit => new MusicLayer
            {
                Name = edit.Name.Trim(),
                MusicIndex = edit.MusicIndex,
                MuteMusic = edit.MuteMusic,
                MuteHitSound = edit.MuteHitSound,
                Visible = edit.Visible,
            }).ToList();
            if (result.Count == 0)
            {
                result.Add(new MusicLayer { Name = "主音乐", Visible = true });
            }
            result[0].MusicIndex = null;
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
        var isFirst = index == 0;
        var border = new Border
        {
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SurfaceAltBrush"],
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12),
        };
        var panel = new StackPanel { Spacing = 8 };

        var header = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
        };
        var nameBox = new TextBox { Text = edit.Name, PlaceholderText = $"音乐 {index}" };
        nameBox.TextChanged += (_, _) => edit.Name = nameBox.Text;
        Grid.SetColumn(nameBox, 0);
        header.Children.Add(nameBox);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        if (!isFirst)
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

        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        controls.Children.Add(new TextBlock
        {
            Text = isFirst ? "主音乐" : "指派音乐",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (!isFirst)
        {
            if (edit.MusicIndex.HasValue &&
                (edit.MusicIndex.Value < 0 || edit.MusicIndex.Value >= musicNames.Count))
            {
                edit.MusicIndex = null;
            }

            var combo = new ComboBox
            {
                MinWidth = 150,
                SelectedIndex = edit.MusicIndex.HasValue ? edit.MusicIndex.Value + 1 : 0,
            };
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
        controls.Children.Add(NewToggle("启用", edit.Visible, value => edit.Visible = value));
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
}
