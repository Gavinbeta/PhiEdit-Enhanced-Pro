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
        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        var token = cancellation.Token;

        SourceText.Text = path;
        SetBusy(true, "正在解码音频…");
        RecommendedValue.Text = "建议值 --";
        BpmValue.Text = "全速 --";
        BpmHalfValue.Text = "半速 --";
        TrustValue.Text = "可信度 --";
        TrustAdvice.Text = string.Empty;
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

            ShowResult(result);
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_cancellation, cancellation))
            {
                SetBusy(false, "已取消。");
            }
        }
        catch (Exception exception)
        {
            if (!ReferenceEquals(_cancellation, cancellation))
            {
                return;
            }

            // 解码失败属于「检测失败」，不是程序错误：
            // 明确区分开来，用户才知道是该换文件还是该反馈问题。
            SetBusy(false, "检测失败。");
            BpmValue.Text = "全速 --";
            BpmHalfValue.Text = "半速 --";
            TrustValue.Text = "检测失败";
            TrustValue.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.IndianRed);
            TrustAdvice.Text = BuildAdvice(BpmTrustLevel.Failed);
            TrustAdvice.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.IndianRed);
            WarningText.Text = $"无法分析此音频：{exception.Message}";
        }
    }

    private void ShowResult(BpmAnalysisResult result)
    {
        SetBusy(false, "分析完成。");

        // 可信度由独立的评估器给出：单一指标无法判定速度是否可靠，
        // 这里综合网格匹配、局部速度稳定、独立算法一致性与候选优势共同判定。
        var assessment = result.Assessment;

        if (assessment.TrustLevel == BpmTrustLevel.Failed)
        {
            RecommendedValue.Text = "建议值 --";
            BpmValue.Text = "全速 --";
            BpmHalfValue.Text = "半速 --";
            TrustValue.Text = "检测失败";
            TrustValue.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(
                Microsoft.UI.Colors.IndianRed);
            TrustAdvice.Text = BuildAdvice(BpmTrustLevel.Failed);
            TrustAdvice.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(
                Microsoft.UI.Colors.IndianRed);
            WarningText.Text = "无法分析此音频，请检查音频文件或更换文件。";
            Timeline.Clear();
            return;
        }

        // 建议值是制谱实际该填的 BPM。低可信时不给建议——
        // 证据不足以支撑任何速度结论，这时只说明「未能可靠确定」。
        RecommendedValue.Text = assessment.RecommendedBpm > 0
            ? $"建议值 {assessment.RecommendedBpm:0.00}"
            : "建议值 --";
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

        // 建议值与可信度用同一个颜色，一眼能看出这份建议有多可靠。
        var trustBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(
            assessment.TrustLevel switch
            {
                BpmTrustLevel.High => Microsoft.UI.Colors.MediumSeaGreen,
                BpmTrustLevel.Medium => Microsoft.UI.Colors.DarkGoldenrod,
                BpmTrustLevel.Low => Microsoft.UI.Colors.DarkOrange,
                _ => Microsoft.UI.Colors.IndianRed,
            });

        TrustValue.Foreground = trustBrush;
        RecommendedValue.Foreground = trustBrush;

        // 可信度右侧并列一条「建议做法」：光看等级不够，得知道下一步做什么。
        // 颜色沿用可信度的画刷，等级与处置建议保持一致。
        TrustAdvice.Text = BuildAdvice(assessment.TrustLevel);
        TrustAdvice.Foreground = trustBrush;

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
        RecommendLevelValue.Text = assessment.RecommendedLevel switch
        {
            1 => "双速",
            -1 => "半速",
            _ => "全速",
        };
        WarningText.Text = BuildGuidance(assessment);

        Timeline.Show(result);
    }

    /// <summary>
    /// 按可信等级给出「建议做法」：紧跟在可信度右侧的一句话，
    /// 告诉用户拿到这个结果之后该做什么。
    ///
    /// 与 <see cref="BuildGuidance"/> 分工不同：那条说明「检测到了什么」，
    /// 这一条说明「该怎么办」，两者互不重复。
    /// </summary>
    private static string BuildAdvice(BpmTrustLevel level) => level switch
    {
        BpmTrustLevel.High => "可直接采用",
        BpmTrustLevel.Medium => "建议试听确认",
        BpmTrustLevel.Low => "建议使用其他软件二次确认",
        BpmTrustLevel.VariableTempo => "建议分段标记速度",
        BpmTrustLevel.Failed => "请更换音频文件",
        _ => string.Empty,
    };

    /// <summary>
    /// 按可信等级给出面向制谱用户的提示，措辞区分「可作初始值」、
    /// 「建议试听确认」与「未能可靠确定」。
    /// </summary>
    private static string BuildGuidance(BpmAssessment assessment)
    {
        if (assessment.TrustLevel == BpmTrustLevel.Failed)
        {
            return "无法分析此音频，请检查音频文件或更换文件。";
        }

        if (assessment.TrustLevel == BpmTrustLevel.High)
        {
            return $"检测到较稳定的节拍，建议 BPM：{assessment.RecommendedBpm:0.00}。可作为制谱初始值。";
        }

        if (assessment.TrustLevel == BpmTrustLevel.Medium)
        {
            return $"检测到候选 BPM：{assessment.RecommendedBpm:0.00}，但节拍匹配程度一般，建议试听确认。";
        }

        if (assessment.TrustLevel == BpmTrustLevel.VariableTempo)
        {
            return "检测到明显的速度变化，这首曲子可能不适合使用单一 BPM。";
        }

        // 低可信：把具体的警告一并列出，让人知道该留意哪里。
        return assessment.Warnings.Count > 0
            ? string.Join(" ", assessment.Warnings)
            : "未能可靠确定歌曲 BPM。检测到多个可能的节奏周期，请手动确认。";
    }

    /// <summary>在状态行显示一条提示信息。</summary>
    public void SetStatus(string status) => StatusText.Text = status;

    private void SetBusy(bool busy, string status)
    {
        BusyRing.IsActive = busy;
        StatusText.Text = status;
    }
}
