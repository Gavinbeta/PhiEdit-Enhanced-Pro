using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PhiEdit.App.Views;

/// <summary>开始页「其他音乐」列表中的一行：上移/下移、波形、文件名、删除、BPM、自动填入。</summary>
public sealed class StartMusicRow
{
    private readonly Button _moveUpButton;
    private readonly Button _moveDownButton;
    private readonly Button _deleteButton;
    private readonly Button _autoFillButton;
    private readonly TextBox _bpmBox;
    private readonly TextBlock _fileName;
    private readonly TextBlock _placeholder;

    public StartMusicRow(string path)
    {
        Path = path;
        Root = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(200) },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Margin = new Thickness(0, 2, 0, 0),
        };

        var moves = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        _moveUpButton = new Button
        {
            Width = 28, Height = 22, Padding = new Thickness(0),
            Content = new FontIcon { Glyph = "\uE70E", FontSize = 11 },
        };
        _moveUpButton.Click += (_, _) => MoveUpRequested?.Invoke(this, EventArgs.Empty);
        _moveDownButton = new Button
        {
            Width = 28, Height = 22, Padding = new Thickness(0),
            Content = new FontIcon { Glyph = "\uE70D", FontSize = 11 },
        };
        _moveDownButton.Click += (_, _) => MoveDownRequested?.Invoke(this, EventArgs.Empty);
        moves.Children.Add(_moveUpButton);
        moves.Children.Add(_moveDownButton);
        ToolTipService.SetToolTip(_moveUpButton, "上移");
        ToolTipService.SetToolTip(_moveDownButton, "下移");
        Grid.SetColumn(moves, 0);
        Root.Children.Add(moves);

        var wave = new Border
        {
            Height = 48,
            Margin = new Thickness(10, 0, 0, 0),
            BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["StrokeBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SurfaceBrush"],
        };
        var waveContent = new Grid();
        _placeholder = new TextBlock
        {
            Text = "暂无音乐",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextSecondaryBrush"],
            Visibility = Visibility.Collapsed,
        };
        var bars = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 2,
        };
        foreach (var height in new[] { 12, 24, 8, 30, 16, 26, 10, 20 })
        {
            bars.Children.Add(new Microsoft.UI.Xaml.Shapes.Rectangle
            {
                Width = 2,
                Height = height,
                Fill = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentBrush"],
            });
        }
        waveContent.Children.Add(bars);
        waveContent.Children.Add(_placeholder);
        wave.Child = waveContent;
        Grid.SetColumn(wave, 1);
        Root.Children.Add(wave);

        _fileName = new TextBlock
        {
            Text = LandingPage.TrimPathTail(path, 34),
            Margin = new Thickness(10, 0, 0, 0),
            FontSize = 12,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextSecondaryBrush"],
        };
        Grid.SetColumn(_fileName, 2);
        Root.Children.Add(_fileName);

        _deleteButton = new Button { Content = "删除", Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _deleteButton.Click += (_, _) => RemoveRequested?.Invoke(this, EventArgs.Empty);
        Grid.SetColumn(_deleteButton, 3);
        Root.Children.Add(_deleteButton);

        var bpmGroup = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        bpmGroup.Children.Add(new TextBlock
        {
            Text = "BPM:", FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextSecondaryBrush"],
        });
        _bpmBox = new TextBox { Width = 72 };
        bpmGroup.Children.Add(_bpmBox);
        Grid.SetColumn(bpmGroup, 4);
        Root.Children.Add(bpmGroup);

        _autoFillButton = new Button { Content = "自动填入", Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _autoFillButton.Click += (_, _) => AutoFillRequested?.Invoke(this, EventArgs.Empty);
        Grid.SetColumn(_autoFillButton, 5);
        Root.Children.Add(_autoFillButton);
    }

    public Grid Root { get; }
    public string Path { get; }
    public double Bpm => double.TryParse(_bpmBox.Text, out var value) ? value : 0;

    public event EventHandler? MoveUpRequested;
    public event EventHandler? MoveDownRequested;
    public event EventHandler? RemoveRequested;
    public event EventHandler? AutoFillRequested;

    public void SetIndex(int index, int total)
    {
        _moveUpButton.IsEnabled = index > 0;
        _moveDownButton.IsEnabled = index < total - 1;
    }

    public void SetBpm(double value)
    {
        _bpmBox.Text = value > 0 ? value.ToString("0.00") : string.Empty;
    }

    public void SetBusy(bool busy)
    {
        _autoFillButton.IsEnabled = !busy;
        _placeholder.Text = "分析中…";
        _placeholder.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetStatus(string status)
    {
        _placeholder.Text = status;
        _placeholder.Visibility = Visibility.Visible;
    }
}
