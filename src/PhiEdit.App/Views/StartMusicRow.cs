using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace PhiEdit.App.Views;

/// <summary>开始页「其他音乐」列表中的一行：上移/下移、波形、文件名、删除、BPM、自动填入。
/// 宽度不足时删除/BPM/自动填入自动换到第二行。</summary>
public sealed class StartMusicRow
{
    private readonly Button _moveUpButton;
    private readonly Button _moveDownButton;
    private readonly Button _deleteButton;
    private readonly Button _autoFillButton;
    private readonly TextBox _bpmBox;
    private readonly TextBlock _fileName;
    private readonly TextBlock _placeholder;
    private readonly StackPanel _moves;
    private readonly Border _wave;
    private readonly Grid _bpmGroup;
    private readonly Grid _root;
    private bool _narrow;

    public StartMusicRow(string path)
    {
        Path = path;

        _moves = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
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
        ToolTipService.SetToolTip(_moveUpButton, "上移");
        ToolTipService.SetToolTip(_moveDownButton, "下移");
        _moves.Children.Add(_moveUpButton);
        _moves.Children.Add(_moveDownButton);

        _wave = new Border
        {
            Height = 48,
            MinWidth = 120,
            Margin = new Thickness(12, 0, 0, 0),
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
            bars.Children.Add(new Rectangle
            {
                Width = 2, Height = height,
                Fill = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentBrush"],
            });
        }
        waveContent.Children.Add(bars);
        waveContent.Children.Add(_placeholder);
        _wave.Child = waveContent;

        _fileName = new TextBlock
        {
            Text = LandingPage.TrimPathTail(path, 34),
            Margin = new Thickness(10, 0, 0, 0),
            FontSize = 12,
            MinWidth = 120,
            TextAlignment = TextAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextSecondaryBrush"],
        };

        _deleteButton = new Button { Content = "删除", Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _deleteButton.Click += (_, _) => RemoveRequested?.Invoke(this, EventArgs.Empty);

        _bpmGroup = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(72) } },
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _bpmGroup.Children.Add(new TextBlock
        {
            Text = "BPM:", FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextSecondaryBrush"],
        });
        _bpmBox = new TextBox();
        Grid.SetColumn(_bpmBox, 1);
        _bpmGroup.Children.Add(_bpmBox);

        _autoFillButton = new Button { Content = "自动填入", Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _autoFillButton.Click += (_, _) => AutoFillRequested?.Invoke(this, EventArgs.Empty);

        _root = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        _root.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 560;
            if (narrow != _narrow)
            {
                _narrow = narrow;
                RebuildLayout();
            }
        };
        RebuildLayout();
    }

    private void RebuildLayout()
    {
        _root.Children.Clear();
        _root.RowDefinitions.Clear();
        _root.ColumnDefinitions.Clear();
        if (_narrow)
        {
            // 窄屏：第一行 上移 / 波形 / 路径，第二行 删除 / BPM / 自动填入
            _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Grid.SetRow(_moves, 0); Grid.SetColumn(_moves, 0); Grid.SetRowSpan(_moves, 2);
            Grid.SetRow(_wave, 0); Grid.SetColumn(_wave, 1);
            Grid.SetRow(_fileName, 0); Grid.SetColumn(_fileName, 2);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 0,
                Margin = new Thickness(0, 6, 0, 0),
            };
            actions.Children.Add(_deleteButton);
            actions.Children.Add(_bpmGroup);
            actions.Children.Add(_autoFillButton);
            Grid.SetRow(actions, 1); Grid.SetColumn(actions, 0); Grid.SetColumnSpan(actions, 3);

            _root.Children.Add(_moves);
            _root.Children.Add(_wave);
            _root.Children.Add(_fileName);
            _root.Children.Add(actions);
        }
        else
        {
            // 宽屏：波形与路径平分，后面依次删除 / BPM / 自动填入
            _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid.SetColumn(_moves, 0);
            Grid.SetColumn(_wave, 1);
            Grid.SetColumn(_fileName, 2);
            Grid.SetColumn(_deleteButton, 3);
            Grid.SetColumn(_bpmGroup, 4);
            Grid.SetColumn(_autoFillButton, 5);

            _root.Children.Add(_moves);
            _root.Children.Add(_wave);
            _root.Children.Add(_fileName);
            _root.Children.Add(_deleteButton);
            _root.Children.Add(_bpmGroup);
            _root.Children.Add(_autoFillButton);
        }
    }

    public Grid Root => _root;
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
        _autoFillButton.Content = busy ? "请稍候" : "自动填入";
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
