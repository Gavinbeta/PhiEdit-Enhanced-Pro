using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using PhiEdit.App.Services.Audio;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PhiEdit.App.Views;

/// <summary>开始页收集到的新谱面草稿数据。</summary>
public sealed class StartChartDraft
{
    public string? CoverPath { get; set; }
    public string? MainMusicPath { get; set; }
    public double MainBpm { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Difficulty { get; set; } = string.Empty;
    public int LineCount { get; set; } = 1;
    public IReadOnlyList<StartMusicDraft> OtherMusic { get; set; } = Array.Empty<StartMusicDraft>();
}

/// <summary>其他音乐的一行草稿数据。</summary>
public sealed class StartMusicDraft
{
    public string? Path { get; set; }
    public double Bpm { get; set; }
}

/// <summary>开始页的交互逻辑（文件选择、音乐列表、响应式布局）。</summary>
public sealed partial class LandingPage
{
    /// <summary>用户点击确认创建，携带当前表单草稿。</summary>
    public event EventHandler<StartChartDraft>? StartCreateRequested;

    private string? _startCoverPath;
    private string? _startMainMusicPath;
    private readonly List<StartMusicRow> _otherMusicRows = new();

    /// <summary>响应式布局：空间不足时音乐分组移到封面/信息下方。</summary>
    private void OnStartContentSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 880;
        if (narrow == _startNarrow)
        {
            return;
        }
        _startNarrow = narrow;
        if (narrow)
        {
            StartTopGrid.ColumnDefinitions.Clear();
            StartTopGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(StartCoverGroup, 0);
            Grid.SetRow(StartCoverGroup, 0);
            Grid.SetRowSpan(StartCoverGroup, 1);
            StartCoverGroup.Margin = new Thickness(0, 0, 0, 10);

            Grid.SetColumn(StartInfoGroup, 0);
            Grid.SetRow(StartInfoGroup, 1);
            Grid.SetRowSpan(StartInfoGroup, 1);
            StartInfoGroup.Margin = new Thickness(0, 0, 0, 10);

            Grid.SetColumn(StartMusicGroup, 0);
            Grid.SetRow(StartMusicGroup, 2);
            Grid.SetRowSpan(StartMusicGroup, 1);
            StartMusicGroup.Margin = new Thickness(0);
            StartTopGrid.RowDefinitions.Clear();
            StartTopGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            StartTopGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            StartTopGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        else
        {
            StartTopGrid.ColumnDefinitions.Clear();
            StartTopGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
            StartTopGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(StartCoverGroup, 0);
            Grid.SetRow(StartCoverGroup, 0);
            Grid.SetRowSpan(StartCoverGroup, 1);
            StartCoverGroup.Margin = new Thickness(0, 0, 10, 0);

            Grid.SetColumn(StartInfoGroup, 0);
            Grid.SetRow(StartInfoGroup, 1);
            Grid.SetRowSpan(StartInfoGroup, 1);
            StartInfoGroup.Margin = new Thickness(0, 10, 10, 0);

            Grid.SetColumn(StartMusicGroup, 1);
            Grid.SetRow(StartMusicGroup, 0);
            Grid.SetRowSpan(StartMusicGroup, 2);
            StartMusicGroup.Margin = new Thickness(10, 0, 0, 0);
            StartTopGrid.RowDefinitions.Clear();
            StartTopGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            StartTopGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
    }

    private bool _startNarrow;

    /// <summary>主音乐行窄屏换行：删除/BPM/自动填入移到第二行。</summary>
    private void OnStartMainRowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 560;
        if (narrow == _mainRowNarrow)
        {
            return;
        }
        _mainRowNarrow = narrow;
        var grid = StartMainRowGrid;
        grid.RowDefinitions.Clear();
        grid.ColumnDefinitions.Clear();
        foreach (var child in grid.Children)
        {
            if (child is not FrameworkElement element)
            {
                continue;
            }
            Grid.SetRow(element, 0);
            Grid.SetColumnSpan(element, 1);
            Grid.SetRowSpan(element, 1);
        }
        if (narrow)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(StartMainWaveBox, 0);
            Grid.SetColumn(StartMainFileName, 1);
            Grid.SetRow(StartMainDeleteButton, 1);
            Grid.SetColumn(StartMainDeleteButton, 0);
            Grid.SetRow(StartMainBpmGroup, 1);
            Grid.SetColumn(StartMainBpmGroup, 1);
            Grid.SetRow(StartMainAutoFillButton, 1);
            Grid.SetColumn(StartMainAutoFillButton, 2);
        }
        else
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(StartMainWaveBox, 0);
            Grid.SetColumn(StartMainFileName, 1);
            Grid.SetColumn(StartMainDeleteButton, 2);
            Grid.SetColumn(StartMainBpmGroup, 3);
            Grid.SetColumn(StartMainAutoFillButton, 4);
        }
    }

    private bool _mainRowNarrow;

    // ---------------------------------------------------------------- 封面

    private async void OnStartCoverClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".bmp", ".webp" })
        {
            picker.FileTypeFilter.Add(ext);
        }
        InitializeWithWindow.Initialize(picker, GetWindowHandle());
        var file = await picker.PickSingleFileAsync();
        if (file is null)
        {
            return;
        }
        _startCoverPath = file.Path;
        StartCoverButton.Content = "更换封面";
        StartCoverFileName.Text = TrimPathTail(file.Path, 30);
        StartCoverPlaceholder.Visibility = Visibility.Collapsed;
        try
        {
            StartCoverImage.Source = new BitmapImage(new Uri(file.Path));
            StartCoverImage.Visibility = Visibility.Visible;
        }
        catch
        {
            StartCoverImage.Visibility = Visibility.Collapsed;
            StartCoverPlaceholder.Visibility = Visibility.Visible;
        }
    }

    // ---------------------------------------------------------------- 主音乐

    private async void OnStartMainMusicClick(object sender, RoutedEventArgs e)
    {
        var file = await PickAudioFile();
        if (file is null)
        {
            return;
        }
        _startMainMusicPath = file.Path;
        ApplyMainMusicState();
    }

    private void OnStartMainDeleteClick(object sender, RoutedEventArgs e)
    {
        _startMainMusicPath = null;
        StartMainBpmBox.Text = string.Empty;
        ApplyMainMusicState();
    }

    private void ApplyMainMusicState()
    {
        var hasMusic = !string.IsNullOrWhiteSpace(_startMainMusicPath);
        StartMainMusicButton.Content = hasMusic ? "更换主音乐" : "选择主音乐";
        StartMainFileName.Text = hasMusic ? TrimPathTail(_startMainMusicPath!, 34) : string.Empty;
        StartMainWavePlaceholder.Visibility = hasMusic ? Visibility.Collapsed : Visibility.Visible;
        StartMainWaveform.Visibility = hasMusic ? Visibility.Visible : Visibility.Collapsed;
        StartMainDeleteButton.IsEnabled = hasMusic;
        StartMainBpmBox.IsEnabled = hasMusic;
        StartMainAutoFillButton.IsEnabled = hasMusic;
        StartMainDurationText.Text = "时长未知";
    }

    private async void OnStartMainAutoFillClick(object sender, RoutedEventArgs e)
    {
        if (_startMainMusicPath is null)
        {
            return;
        }
        StartMainAutoFillButton.IsEnabled = false;
        try
        {
            var result = await new BpmAnalysisService().AnalyzeAsync(_startMainMusicPath);
            StartMainBpmBox.Text = result.Bpm.ToString("0.00");
            StartMainDurationText.Text = $"时长 {result.DurationSeconds:0.0}s";
        }
        catch
        {
            StartMainDurationText.Text = "自动填入失败";
        }
        finally
        {
            StartMainAutoFillButton.IsEnabled = true;
        }
    }

    // ---------------------------------------------------------------- 其他音乐列表

    private async void OnStartAddOtherMusicClick(object sender, RoutedEventArgs e)
    {
        var file = await PickAudioFile();
        if (file is null)
        {
            return;
        }
        var row = new StartMusicRow(file.Path);
        row.RemoveRequested += (_, _) =>
        {
            _otherMusicRows.Remove(row);
            StartOtherMusicList.Children.Remove(row.Root);
            RefreshOtherMusicOrder();
        };
        row.MoveUpRequested += (_, _) => MoveOtherMusic(row, -1);
        row.MoveDownRequested += (_, _) => MoveOtherMusic(row, 1);
        row.AutoFillRequested += async (_, _) =>
        {
            row.SetBusy(true);
            try
            {
                var result = await new BpmAnalysisService().AnalyzeAsync(row.Path);
                row.SetBpm(Math.Round(result.Bpm, 2));
            }
            catch
            {
                row.SetStatus("自动填入失败");
            }
            finally
            {
                row.SetBusy(false);
            }
        };
        _otherMusicRows.Add(row);
        StartOtherMusicList.Children.Add(row.Root);
        RefreshOtherMusicOrder();
    }

    private void MoveOtherMusic(StartMusicRow row, int delta)
    {
        var index = _otherMusicRows.IndexOf(row);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _otherMusicRows.Count)
        {
            return;
        }
        _otherMusicRows.RemoveAt(index);
        _otherMusicRows.Insert(target, row);
        RefreshOtherMusicOrder();
    }

    private void RefreshOtherMusicOrder()
    {
        for (var i = 0; i < _otherMusicRows.Count; i++)
        {
            var row = _otherMusicRows[i];
            row.SetIndex(i, _otherMusicRows.Count);
        }
    }

    // ---------------------------------------------------------------- 确认创建

    private void OnStartCreateClick(object sender, RoutedEventArgs e)
    {
        var lineCount = int.TryParse(StartLineCountBox.Text, out var count) && count > 0 ? count : 1;
        var draft = new StartChartDraft
        {
            CoverPath = _startCoverPath,
            MainMusicPath = _startMainMusicPath,
            MainBpm = double.TryParse(StartMainBpmBox.Text, out var mainBpm) ? mainBpm : 0,
            Name = StartNameBox.Text.Trim(),
            Author = StartAuthorBox.Text.Trim(),
            Difficulty = StartDifficultyBox.Text.Trim(),
            LineCount = lineCount,
            OtherMusic = _otherMusicRows.Select(r => new StartMusicDraft { Path = r.Path, Bpm = r.Bpm }).ToList(),
        };
        StartCreateRequested?.Invoke(this, draft);
    }

    // ---------------------------------------------------------------- 辅助

    private async Task<Windows.Storage.StorageFile?> PickAudioFile()
    {
        var picker = new FileOpenPicker();
        foreach (var ext in BpmAnalysisService.AudioExtensions)
        {
            picker.FileTypeFilter.Add(ext);
        }
        InitializeWithWindow.Initialize(picker, GetWindowHandle());
        return await picker.PickSingleFileAsync();
    }

    private IntPtr GetWindowHandle()
    {
        var window = App.LandingWindow;
        return window is null ? IntPtr.Zero : WindowNative.GetWindowHandle(window);
    }

    /// <summary>路径过长时保留末尾部分（文件名端），前面加省略号。</summary>
    internal static string TrimPathTail(string path, int maxChars)
    {
        if (string.IsNullOrEmpty(path) || path.Length <= maxChars)
        {
            return path;
        }
        return "..." + path[^maxChars..];
    }
}
