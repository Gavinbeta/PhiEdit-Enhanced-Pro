using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PhiEdit.App.Services.Audio;
using PhiEdit.Core.Bpm;

namespace PhiEdit.App.Views;

/// <summary>
/// BPM 计算器页面：选择音频文件，按专利算法分析速度。
/// 结果同时给出全速与半速两种读法，并由多指标评估出可信等级，
/// 分析在后台线程执行。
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
        TrustValue.Text = "可信度 --";
        DurationValue.Text = "--";
        TransientValue.Text = "--";
        BeatValue.Text = "--";
        BeatLengthValue.Text = "--";
        AliasValue.Text = "--";
        GridHitValue.Text = "--";
        VariationValue.Text = "--";
        CrossValue.Text = "--";
        WarningText.Text = string.Empty;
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
            // 解码失败属于「检测失败」，不是程序错误：
            // 明确区分开来，用户才知道是该换文件还是该反馈问题。
            SetBusy(false, "检测失败。");
            BpmValue.Text = "全速 --";
            BpmHalfValue.Text = "半速 --";
            TrustValue.Text = "检测失败";
            TrustValue.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.IndianRed);
            WarningText.Text = $"无法分析此音频：{exception.Message}";
        }
    }

    private void ShowResult(BpmAnalysisResult result)
    {
        SetBusy(false, "分析完成。");

        // 可信度由独立的评估器给出：单一指标无法判定速度是否可靠，
        // 这里综合网格匹配、局部速度稳定、独立算法一致性与候选优势共同判定。
        var assessment = BpmTrustEvaluator.Evaluate(result, result.CrossTempoBpm);

        if (assessment.TrustLevel == BpmTrustLevel.Failed)
        {
            BpmValue.Text = "全速 --";
            BpmHalfValue.Text = "半速 --";
            TrustValue.Text = "检测失败";
            TrustValue.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(
                Microsoft.UI.Colors.IndianRed);
            WarningText.Text = "无法分析此音频，请检查音频文件或更换文件。";
            Timeline.Clear();
            return;
        }

        SetBusy(false, "分析完成。");
        BpmValue.Text = $"全速 {result.Bpm:0.00}";
        BpmHalfValue.Text = $"半速 {result.HalfTimeBpm:0.00}";

        TrustValue.Text = assessment.TrustLevel switch
        {
            BpmTrustLevel.High => "可信度 高",
            BpmTrustLevel.Medium => "可信度 中",
            BpmTrustLevel.Low => "可信度 低",
            BpmTrustLevel.VariableTempo => "检测到变速",
            _ => "可信度 --",
        };
        TrustValue.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(
            assessment.TrustLevel switch
            {
                BpmTrustLevel.High => Microsoft.UI.Colors.MediumSeaGreen,
                BpmTrustLevel.Medium => Microsoft.UI.Colors.DarkGoldenrod,
                BpmTrustLevel.Low => Microsoft.UI.Colors.DarkOrange,
                _ => Microsoft.UI.Colors.IndianRed,
            });

        DurationValue.Text = $"{result.DurationSeconds:0.0}s";
        TransientValue.Text = $"{result.TransientCount} 个";
        BeatValue.Text = $"{result.BeatGrid.Count} 个";
        BeatLengthValue.Text = result.Bpm > 0 ? $"{60.0 / result.Bpm:0.000}s" : "--";
        AliasValue.Text = $"{result.AliasedBpm:0.00} BPM";
        GridHitValue.Text = $"{assessment.GridHitRate * 100:0.0}%";
        VariationValue.Text = $"{assessment.LocalTempoVariation:0.00}%";
        CrossValue.Text = assessment.AlgorithmDifference is null
            ? "--"
            : $"{assessment.AlgorithmDifference:0.00}%";

        WarningText.Text = assessment.Warnings.Count > 0
            ? string.Join(" ", assessment.Warnings)
            : assessment.TrustLevel == BpmTrustLevel.High
                ? "检测到较稳定的节拍，可作为制谱初始值。"
                : string.Empty;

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
