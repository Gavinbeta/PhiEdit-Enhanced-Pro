using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PhiEdit.Core.Charts;

namespace PhiEdit.App.Views;

/// <summary>
/// 音符层管理弹窗：只管层的显示名、增删与显隐。
/// 音乐指派已独立到 MusicLayerDialog，噪域独立在 BlockAreas。
/// 只编辑 ChartDocument.NoteLayers 的副本，点完成才一次性提交，避免半完成状态。
/// </summary>
public static class NoteLayerDialog
{
    private sealed class LayerEdit
    {
        public int? OriginalIndex { get; init; }
        public string Name { get; set; } = string.Empty;
        public bool Visible { get; set; } = true;
    }

    /// <summary>创建弹窗。onCommit 的 null 槽位表示删除对应旧层，末尾追加为新层。</summary>
    public static ContentDialog Create(ChartDocument document, Action<IReadOnlyList<NoteLayer?>> onCommit)
    {
        var originalCount = document.NoteLayers.Count;
        var edits = document.NoteLayers.Select((layer, index) => new LayerEdit
        {
            OriginalIndex = index,
            Name = layer.Name,
            Visible = layer.Visible,
        }).ToList();

        var root = new StackPanel { Spacing = 12, MinWidth = 460, MaxHeight = 560 };
        var list = new StackPanel { Spacing = 8 };
        var hint = new TextBlock
        {
            Text = "音符层只用于分组音符，音乐与噪域已各自独立管理。层 0 不可删除。",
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
                list.Children.Add(BuildRow(index, edits[index], edits, Rebuild));
            }
        }
        addButton.Click += (_, _) =>
        {
            edits.Add(new LayerEdit { Name = $"层 {edits.Count}", Visible = true });
            Rebuild();
        };
        Rebuild();

        var dialog = new ContentDialog
        {
            Title = "音符层管理",
            Content = root,
            PrimaryButtonText = "完成",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += (_, _) =>
        {
            var result = new List<NoteLayer?>(originalCount);
            for (var index = 0; index < originalCount; index++)
            {
                result.Add(null);
            }

            foreach (var edit in edits)
            {
                var layer = new NoteLayer
                {
                    Name = edit.Name.Trim(),
                    Visible = edit.Visible,
                };
                if (edit.OriginalIndex.HasValue)
                {
                    result[edit.OriginalIndex.Value] = layer;
                }
                else
                {
                    result.Add(layer);
                }
            }
            onCommit(result);
        };
        return dialog;
    }

    private static UIElement BuildRow(int index, LayerEdit edit, List<LayerEdit> edits, Action rebuild)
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
        var nameBox = new TextBox { Text = edit.Name, PlaceholderText = $"层 {index}" };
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

        var toggle = new ToggleSwitch { Header = "参与渲染", IsOn = edit.Visible, MinWidth = 100 };
        toggle.Toggled += (_, _) => edit.Visible = toggle.IsOn;
        panel.Children.Add(toggle);

        border.Child = panel;
        return border;
    }
}
