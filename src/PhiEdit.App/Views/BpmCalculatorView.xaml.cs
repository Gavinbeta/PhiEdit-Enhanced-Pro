using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PhiEdit.App.Services.Audio;
using PhiEdit.Core.Bpm;

namespace PhiEdit.App.Views;

/// <summary>
/// BPM 计算器页面：选择音频或谱面包，按专利算法分析速度，并把结果写回已打开的谱面。
/// 分析在后台线程执行，界面显示进度状态。
/// </summary>
public sealed partial class BpmCalculatorView : UserControl
{
    private readonly BpmAnalysisService _service = new();
    private CancellationTokenSource? _cancellation;
    private BpmAnalysisResult? _result;

    /// <summary>请求选择一个音频文件。</summary>
    public event EventHandler? PickAudioRequested;

    /// <summary>请求选择一个谱面包（内含音频）。</summary>
    public event EventHandler? PickPackageRequested;

    /// <summary>请求把测得的 BPM 写入当前谱面，参数为速度值。</summary>
    public event EventHandler<double>? ApplyBpmRequested;

    public BpmCalculatorView()
    {
        InitializeComponent();
        ReadModeCombo.Items.Add("全速");
        ReadModeCombo.Items.Add("半速（DJ half-time）");
        ReadModeCombo.SelectedIndex = 0;
    }

    private void OnPickAudioClick(object sender, RoutedEventArgs e) => PickAudioRequested?.Invoke(this, EventArgs.Empty);

    private void OnPickPackageClick(object sender, RoutedEventArgs e) => PickPackageRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>载入一个文件并开始分析。</summary>
    public async void LoadFileAsync(string path)
    {
        _cancellation?.Cancel();
        _cancellation?.Dispose();
        _cancellation = new CancellationTokenSource();
        var token = _cancellation.Token;

        SourceText.Text = path;
        SetBusy(true, "正在解码音频…");
        _result = null;
        ApplyButton.IsEnabled = false;
        Timeline.Clear();
        BpmValue.Text = "--";
        BpmHint.Text = "分析中";
        DetailText.Text = "正在按专利算法分析声音能量与瞬态序列。";

        try
        {
            var result = await _service.AnalyzeAsync(path, token).ConfigureAwait(true);
            if (token.IsCancellationRequested)
            {
                return;
            }

            _result = result;
            ShowResult(result);
        }
        catch (OperationCanceledException)
        {
            SetBusy(false, "已取消。");
        }
        catch (Exception exception)
        {
            SetBusy(false, $"分析失败：{exception.Message}");
            BpmHint.Text = "分析失败";
            DetailText.Text = "请确认所选文件是有效的音频或谱面包。";
        }
    }

    private void ShowResult(BpmAnalysisResult result)
    {
        SetBusy(false, "分析完成。");
        _result = result;
        ApplyButton.IsEnabled = result.Bpm > 0;
        UpdateReadout();
    }

    /// <summary>按当前选择的读法（全速 / 半速）刷新数值显示与时间轴。</summary>
    private void UpdateReadout()
    {
        var result = _result;
        if (result is null)
        {
            return;
        }

        var halfTime = ReadModeCombo.SelectedIndex == 1;
        var bpm = halfTime ? result.HalfTimeBpm : result.Bpm;

        BpmValue.Text = bpm > 0 ? bpm.ToString("0.##") : "--";
        BpmHint.Text = bpm <= 0
            ? "未能确定速度"
            : halfTime
                ? $"半速读法 · 全速为 {result.Bpm:0.##} BPM"
                : result.FoldUpApplied
                    ? $"由别名速度 {result.AliasedBpm:0.##} 翻倍得出"
                    : "别名速度即为真实速度";

        var confidence = (result.Confidence * 100).ToString("0");
        var grid = halfTime ? result.HalfTimeBeatGrid : result.BeatGrid;
        DetailText.Text =
            $"别名速度 {result.AliasedBpm:0.##} BPM · 置信度 {confidence}% · " +
            $"分析时长 {result.DurationSeconds:0.0}s · 瞬态 {result.TransientCount} 个 · " +
            $"拍点 {grid.Count} 个 · 拍长 {60.0 / Math.Max(bpm, 1):0.000}s";

        Timeline.Show(result, halfTime);
    }

    private void OnReadModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_result is null)
        {
            return;
        }

        UpdateReadout();
    }

    /// <summary>在状态行显示一条提示信息。</summary>
    public void SetStatus(string status) => StatusText.Text = status;

    private void SetBusy(bool busy, string status)
    {
        BusyRing.IsActive = busy;
        StatusText.Text = status;
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (_result is null || _result.Bpm <= 0)
        {
            return;
        }

        ApplyBpmRequested?.Invoke(this, _result.Bpm);
    }
}
