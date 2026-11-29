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
        ApplyPath(StartCoverFileName, file.Path);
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
        _ = LoadMainWaveformAsync(file.Path);
    }

    /// <summary>解码主音乐并生成波形与时长。</summary>
    private async Task LoadMainWaveformAsync(string path)
    {
        StartMainWaveform.Clear();
        StartMainDurationText.Text = "时长未知";
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            var envelope = await Task.Run(() =>
            {
                var pcm = BpmAnalysisService.Decode(bytes, path);
                return (envelope: WaveformService.BuildEnvelope(pcm), duration: pcm.DurationSeconds);
            });
            // 防止快速换歌时旧结果覆盖新结果。
            if (!string.Equals(_startMainMusicPath, path, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            StartMainWaveform.SetEnvelope(envelope.envelope);
            StartMainDurationText.Text = FormatDuration(envelope.duration);
        }
        catch
        {
            // 解码失败时保留占位波形与“时长未知”，不影响选择状态。
        }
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
        StartMainFileName.Text = string.Empty;
        if (hasMusic)
        {
            ApplyPath(StartMainFileName, _startMainMusicPath!);
        }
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
        StartMainAutoFillButton.Content = "请稍候";
        try
        {
            var result = await new BpmAnalysisService().AnalyzeAsync(_startMainMusicPath);
            StartMainBpmBox.Text = result.Bpm.ToString("0.00");
            StartMainDurationText.Text = FormatDuration(result.DurationSeconds);
        }
        catch
        {
            StartMainDurationText.Text = "自动填入失败";
        }
        finally
        {
            StartMainAutoFillButton.Content = "自动填入";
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
                row.SetDuration(FormatDuration(result.DurationSeconds));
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
        _ = LoadOtherWaveformAsync(row, file.Path);
    }

    /// <summary>解码其他音乐并生成波形与时长。</summary>
    private async Task LoadOtherWaveformAsync(StartMusicRow row, string path)
    {
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            var result = await Task.Run(() =>
            {
                var pcm = BpmAnalysisService.Decode(bytes, path);
                return (envelope: WaveformService.BuildEnvelope(pcm), duration: pcm.DurationSeconds);
            });
            if (!_otherMusicRows.Contains(row))
            {
                return;
            }
            row.SetWaveform(result.envelope);
            row.SetDuration(FormatDuration(result.duration));
        }
        catch
        {
            // 解码失败保留占位状态。
        }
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

    /// <summary>把秒数格式化为与谱面库一致的时长文本。</summary>
    private static string FormatDuration(double seconds)
    {
        var total = seconds > 0 ? (int)Math.Round(seconds) : 0;
        return total > 0 ? $"{total / 60}分{total % 60}秒" : "时长未知";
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

    /// <summary>按控件实际宽度动态截断路径，使文字占满可用空间且始终显示末尾文件名。
    /// width 由 SizeChanged 事件传入新宽度，避免 ActualWidth 尚未更新的时序问题。</summary>
    internal static void ApplyPath(TextBlock block, string path, double? width = null)
    {
        block.Tag = path;
        var fontSize = block.FontSize > 0 ? block.FontSize : 12;
        var actual = width ?? block.ActualWidth;
        // 省略号宽度约为三个 ASCII 字符；预留少量边距。
        var available = actual - fontSize * 1.2;
        if (available <= 0)
        {
            block.Text = path;
            return;
        }

        // 从末尾向前累加字符宽度（CJK 全角按字号，其余按约 0.55 字号），
        // 找到刚好能填满可用宽度的最大后缀，保证路径文本占满且显示文件名端。
        var total = 0.0;
        var take = 0;
        for (var i = path.Length - 1; i >= 0; i--)
        {
            var charWidth = CharWidth(path[i], fontSize);
            if (total + charWidth > available)
            {
                break;
            }
            total += charWidth;
            take++;
        }
        take = Math.Max(1, take);
        block.Text = take >= path.Length ? path : "..." + path[^take..];
    }

    private static double CharWidth(char c, double fontSize)
    {
        // 全角/CJK 字符约为一个字号宽，半角字符约为 0.55 字号宽。
        return c > 0x2E80 ? fontSize : fontSize * 0.55;
    }

    /// <summary>TextBlock 尺寸变化时按新宽度重新截断。</summary>
    internal static void OnPathTextBlockSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is TextBlock block && block.Tag is string path)
        {
            ApplyPath(block, path, e.NewSize.Width);
        }
    }
}
