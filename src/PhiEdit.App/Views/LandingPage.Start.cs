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
    public string Composer { get; set; } = string.Empty;
    public string Charter { get; set; } = string.Empty;
    public string Illustrator { get; set; } = string.Empty;
    public string Difficulty { get; set; } = string.Empty;
    public int LineCount { get; set; } = 1;
    public string? ResourcePackPath { get; set; }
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
    private string? _startResourcePackPath;
    private string? _startMainMusicPath;
    private int _mainWaveformRevision;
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
        // 导入音频：只自动分析波形与时长，不计算 BPM。
        _ = LoadMainWaveformAsync(file.Path);
    }

    /// <summary>导入主音乐后自动生成波形与时长（不计算 BPM）。</summary>
    private async Task LoadMainWaveformAsync(string path)
    {
        var revision = ++_mainWaveformRevision;
        StartMainWaveform.Clear();
        StartMainDurationText.Text = "时长未知";
        StartMainWavePlaceholder.Visibility = Visibility.Collapsed;
        StartMainAnalyzingText.Visibility = Visibility.Visible;
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            var result = await Task.Run(() =>
            {
                var pcm = BpmAnalysisService.Decode(bytes, path);
                return (envelope: WaveformService.BuildEnvelope(pcm), duration: pcm.DurationSeconds);
            });
            if (revision != _mainWaveformRevision ||
                !string.Equals(_startMainMusicPath, path, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            StartMainWaveform.SetEnvelope(result.envelope);
            StartMainDurationText.Text = FormatDuration(result.duration);
            WriteDiag($"主音乐波形生成成功: {path}, 时长={result.duration:F1}s, 包络点={result.envelope.Length}");
        }
        catch (Exception ex)
        {
            WriteDiag($"主音乐波形生成失败: {path}\n{ex}");
            if (revision == _mainWaveformRevision)
            {
                StartMainDurationText.Text = "时长未知";
            }
        }
        finally
        {
            if (revision == _mainWaveformRevision)
            {
                StartMainAnalyzingText.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void OnStartMainDeleteClick(object sender, RoutedEventArgs e)
    {
        _mainWaveformRevision++;
        _startMainMusicPath = null;
        StartMainBpmBox.Text = string.Empty;
        StartMainWaveform.Clear();
        StartMainAnalyzingText.Visibility = Visibility.Collapsed;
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
        StartMainDeleteButton.IsEnabled = hasMusic;
        StartMainBpmBox.IsEnabled = hasMusic;
        StartMainAutoFillButton.IsEnabled = hasMusic;
        StartMainDurationText.Text = "时长未知";
    }

    /// <summary>点击自动填入：只计算 BPM 并填入，不触碰波形与时长。</summary>
    private async void OnStartMainAutoFillClick(object sender, RoutedEventArgs e)
    {
        var path = _startMainMusicPath;
        if (path is null)
        {
            return;
        }
        StartMainAutoFillButton.IsEnabled = false;
        StartMainAutoFillButton.Content = "请稍候";
        try
        {
            var result = await new BpmAnalysisService().AnalyzeAsync(path);
            if (!string.Equals(_startMainMusicPath, path, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            StartMainBpmBox.Text = result.Bpm.ToString("0.00");
        }
        catch
        {
            // 分析失败时保留原 BPM 值。
        }
        finally
        {
            StartMainAutoFillButton.Content = "自动填入";
            StartMainAutoFillButton.IsEnabled = !string.IsNullOrWhiteSpace(_startMainMusicPath);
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
        row.AutoFillRequested += async (_, _) => await AutoFillOtherBpmAsync(row);
        _otherMusicRows.Add(row);
        StartOtherMusicList.Children.Add(row.Root);
        RefreshOtherMusicOrder();
        // 导入音频：只自动生成波形与时长，不计算 BPM。
        _ = LoadOtherWaveformAsync(row, file.Path);
    }

    /// <summary>导入其他音乐后只生成波形与时长（不计算 BPM）。</summary>
    private async Task LoadOtherWaveformAsync(StartMusicRow row, string path)
    {
        row.SetBusy(true);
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
            WriteDiag($"其他音乐波形生成成功: {path}, 时长={result.duration:F1}s, 包络点={result.envelope.Length}");
        }
        catch (Exception ex)
        {
            WriteDiag($"其他音乐波形生成失败: {path}\n{ex}");
        }
        finally
        {
            row.SetBusy(false);
        }
    }

    /// <summary>点击自动填入：只计算 BPM 并填入，不触碰波形与时长。</summary>
    private async Task AutoFillOtherBpmAsync(StartMusicRow row)
    {
        var path = row.Path;
        row.SetBusy(true);
        try
        {
            var result = await new BpmAnalysisService().AnalyzeAsync(path);
            if (!_otherMusicRows.Contains(row))
            {
                return;
            }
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
            Composer = StartComposerBox.Text.Trim(),
            Charter = StartCharterBox.Text.Trim(),
            Illustrator = StartIllustratorBox.Text.Trim(),
            Difficulty = StartDifficultyBox.Text.Trim(),
            LineCount = lineCount,
            ResourcePackPath = _startResourcePackPath,
            OtherMusic = _otherMusicRows.Select(r => new StartMusicDraft { Path = r.Path, Bpm = r.Bpm }).ToList(),
        };
        StartCreateRequested?.Invoke(this, draft);
    }

    /// <summary>设置新建页选中的资源包（由主窗口文件选择器回调）。</summary>
    public void SetResourcePack(string? path)
    {
        _startResourcePackPath = path;
        ResourcePackName = string.IsNullOrWhiteSpace(path) ? "未选择资源包" : Path.GetFileName(path);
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

    /// <summary>把诊断信息追加到本地日志，便于定位波形/解码问题。</summary>
    private static void WriteDiag(string message)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PhiEditEnhancedPro");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "start-audio-diag.log");
            File.AppendAllText(path, $"[{DateTime.Now:HH:mm:ss}] {message}\n");
        }
        catch
        {
            // 诊断日志写入失败不影响功能。
        }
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
