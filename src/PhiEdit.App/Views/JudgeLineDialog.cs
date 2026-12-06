using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PhiEdit.Core.Charts;

namespace PhiEdit.App.Views;

/// <summary>
/// 判定线管理弹窗：新增/删除判定线、修改显示名（仅界面显示，不改变谱面文件内容）。
/// 改名直接作用于判定线对象；增删通过回调交给编辑器以保证撤销栈一致。
/// </summary>
public static class JudgeLineDialog
{
    /// <summary>
    /// 创建弹窗。onAdd 新增判定线，onRemove 删除指定判定线，onChanged 在任一操作后刷新界面。
    /// </summary>
    public static ContentDialog Create(
        IList<JudgeLine> lines,
        Action onAdd,
        Action<JudgeLine> onRemove,
        Action onChanged)
    {
        var root = new StackPanel { Spacing = 10, MinWidth = 460, MaxHeight = 560 };
        var hint = new TextBlock
        {
            Text = "显示名仅用于界面识别，不会写入谱面文件。",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextSecondaryBrush"],
        };
        root.Children.Add(hint);

        var list = new StackPanel { Spacing = 6 };
        root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 400 });

        void Rebuild()
        {
            list.Children.Clear();
            for (var index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                var captured = line;
                var nameBox = new TextBox
                {
                    Text = line.DisplayName,
                    PlaceholderText = $"判定线 {line.Number}",
                    MinWidth = 170,
                };
                nameBox.TextChanged += (_, _) => captured.DisplayName = nameBox.Text.Trim();

                var removeButton = new Button
                {
                    Content = "删除",
                    IsEnabled = lines.Count > 1,
                };
                removeButton.Click += (_, _) =>
                {
                    onRemove(captured);
                    Rebuild();
                    onChanged();
                };

                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(nameBox);
                row.Children.Add(removeButton);
                list.Children.Add(row);
            }
        }

        var addButton = new Button { Content = "+ 新增判定线", HorizontalAlignment = HorizontalAlignment.Left };
        addButton.Click += (_, _) =>
        {
            onAdd();
            Rebuild();
            onChanged();
        };
        root.Children.Add(addButton);
        Rebuild();

        return new ContentDialog
        {
            Title = "判定线管理",
            Content = root,
            PrimaryButtonText = "完成",
            DefaultButton = ContentDialogButton.Primary,
        };
    }
}
