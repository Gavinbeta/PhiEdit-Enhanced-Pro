using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PhiEdit.App.Services.Audio;
using PhiEdit.Core.Bpm;

namespace PhiEdit.App.Views;

/// <summary>
/// BPM 计算器页面：选择音频文件，按专利算法分析速度。
/// 结果同时给出全速与半速两种读法，分析在后台线程执行。
/// </summary>
public sealed partial class BpmCalculatorView : UserControl
{
    private readonly BpmAnalysisService _service = new();
    private CancellationTokenSource? _cancellation;
    private BpmAnalysisResult? _result;

    /// <summary>请求选择一个音频文件。</summary>
    public event EventHandler? PickAudioRequested;

    public BpmCalculatorView()
    {
        InitializeComponent();
    }

    private void OnPickAudioClick(object sender, RoutedEventArgs e) => PickAudioRequested?.Invoke(this, EventArgs.Empty);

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
        BpmValue.Text = "全速 --";
        BpmHalfValue.Text = "半速 --";
        DurationValue.Text = "--";
        TransientValue.Text = "--";
        BeatValue.Text = "--";
        BeatLengthValue.Text = "--";
        AliasValue.Text = "--";
        ConfidenceValue.Text = "--";
        Timeline.Clear();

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
        }
    }

    private void ShowResult(BpmAnalysisResult result)
    {
        SetBusy(false, "分析完成。");

        BpmValue.Text = result.Bpm > 0 ? $"全速 {result.Bpm:0.00}" : "全速 --";
        BpmHalfValue.Text = result.HalfTimeBpm > 0 ? $"半速 {result.HalfTimeBpm:0.00}" : "半速 --";

        DurationValue.Text = $"{result.DurationSeconds:0.0}s";
        TransientValue.Text = $"{result.TransientCount} 个";
        BeatValue.Text = $"{result.BeatGrid.Count} 个";
        BeatLengthValue.Text = result.Bpm > 0 ? $"{60.0 / result.Bpm:0.000}s" : "--";
        AliasValue.Text = $"{result.AliasedBpm:0.00} BPM";
        ConfidenceValue.Text = $"{result.Confidence * 100:0}%";

        Timeline.Show(result);
    }

    /// <summary>在状态行显示一条提示信息。</summary>
    public void SetStatus(string status) => StatusText.Text = status;

    private void SetBusy(bool busy, string status)
    {
        BusyRing.IsActive = busy;
        StatusText.Text = status;
    }
}
