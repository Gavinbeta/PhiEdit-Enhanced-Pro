using PhiEdit.Core.Bpm;
using Xunit;

namespace PhiEdit.Core.Tests;

/// <summary>
/// BPM 分析器的测试。全部使用合成信号，保证不依赖外部音频素材。
/// 合成信号按给定速度放置起音，用于验证专利算法在已知速度下的判定。
/// </summary>
public class BpmAnalyzerTests
{
    private const int SampleRate = 44100;

    /// <summary>合成每拍一个全频瞬态的信号，最接近「纯节拍」的理想情形。</summary>
    private static double[] SynthesizeClicks(double bpm, double seconds)
    {
        var total = (int)(seconds * SampleRate);
        var signal = new double[total];
        var interval = 60.0 / bpm;
        var rng = new Random(20240607);

        for (var beat = 0.0; beat * interval < seconds; beat++)
        {
            var start = (int)(beat * interval * SampleRate);
            var length = (int)(0.02 * SampleRate);
            for (var i = 0; i < length && start + i < total; i++)
            {
                var env = Math.Exp(-(double)i / SampleRate * 160.0);
                signal[start + i] += 0.8 * env * (rng.NextDouble() * 2 - 1);
            }
        }

        return signal;
    }

    /// <summary>合成每拍一个低频鼓点的信号。</summary>
    private static double[] SynthesizeKicks(double bpm, double seconds)
    {
        var total = (int)(seconds * SampleRate);
        var signal = new double[total];
        var interval = 60.0 / bpm;

        for (var beat = 0.0; beat * interval < seconds; beat++)
        {
            var start = (int)(beat * interval * SampleRate);
            var length = (int)(0.18 * SampleRate);
            for (var i = 0; i < length && start + i < total; i++)
            {
                var t = (double)i / SampleRate;
                signal[start + i] += 0.9 * Math.Exp(-t * 28.0) * Math.Sin(2 * Math.PI * 55.0 * t);
            }
        }

        return signal;
    }

    [Theory]
    [InlineData(90)]
    [InlineData(120)]
    [InlineData(160)]
    public void Detect_ClickSignal_MatchesExpectedTempo(double bpm)
    {
        var signal = SynthesizeClicks(bpm, 20);
        var result = BpmAnalyzer.Analyze(signal, SampleRate);

        Assert.True(Math.Abs(result.Bpm - bpm) < 2.0,
            $"期望 {bpm} BPM，实际 {result.Bpm} BPM（别名 {result.AliasedBpm}）。");
    }

    [Theory]
    [InlineData(120)]
    [InlineData(140)]
    public void Detect_KickSignal_MatchesExpectedTempo(double bpm)
    {
        var signal = SynthesizeKicks(bpm, 20);
        var result = BpmAnalyzer.Analyze(signal, SampleRate);

        Assert.True(Math.Abs(result.Bpm - bpm) < 2.0,
            $"期望 {bpm} BPM，实际 {result.Bpm} BPM（别名 {result.AliasedBpm}）。");
    }

    [Theory]
    [InlineData(200)]
    [InlineData(210)]
    [InlineData(240)]
    public void Detect_TempoAboveSearchRange_IsDoubledFromAlias(double bpm)
    {
        var signal = SynthesizeClicks(bpm, 24);
        var result = BpmAnalyzer.Analyze(signal, SampleRate);

        // 专利 FIG.2 的搜索范围是 82~164 BPM，更快的速度只能先搜到一半的别名速度，
        // 再由 FIG.3 的折叠上升箱判定需要翻倍。
        Assert.True(result.AliasedBpm < bpm, $"别名速度 {result.AliasedBpm} 应小于真实速度 {bpm}。");
        Assert.True(Math.Abs(result.Bpm - bpm) < 2.0,
            $"期望 {bpm} BPM，实际 {result.Bpm} BPM（别名 {result.AliasedBpm}）。");
        Assert.True(result.FoldUpApplied, "高于搜索范围的速度应当触发倍频修正。");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Analyze_InvalidHopSize_FailsFast(int hopSize)
    {
        var options = new BpmAnalysisOptions { HopSize = hopSize };
        Assert.Throws<ArgumentOutOfRangeException>(() => BpmAnalyzer.Analyze(new double[1], SampleRate, options));
    }

    [Fact]
    public void Analyze_InvalidTempoStep_FailsFast()
    {
        var options = new BpmAnalysisOptions { TempoStep = double.NaN };
        Assert.Throws<ArgumentOutOfRangeException>(() => BpmAnalyzer.Analyze(new double[1], SampleRate, options));
    }

    [Fact]
    public void Analyze_TooShortAudio_ReturnsEmptyResult()
    {
        var signal = SynthesizeClicks(120, 1.0);
        var result = BpmAnalyzer.Analyze(signal, SampleRate);

        Assert.Equal(0, result.Bpm);
        Assert.Empty(result.BeatGrid);
    }

    [Fact]
    public void Analyze_Silence_ReturnsEmptyResult()
    {
        var result = BpmAnalyzer.Analyze(new double[SampleRate * 10], SampleRate);

        Assert.Equal(0, result.Bpm);
        Assert.Empty(result.TransientPositions);
    }

    [Fact]
    public void Analyze_ProducesBeatGrid_AlignedWithQuarterNotes()
    {
        var bpm = 120.0;
        var signal = SynthesizeClicks(bpm, 20);
        var result = BpmAnalyzer.Analyze(signal, SampleRate);

        Assert.NotEmpty(result.BeatGrid);
        var quarter = 60.0 / bpm;
        for (var i = 1; i < result.BeatGrid.Count; i++)
        {
            var gap = result.BeatGrid[i] - result.BeatGrid[i - 1];
            Assert.True(Math.Abs(gap - quarter) < quarter * 0.01,
                $"相邻拍点间隔应接近 {quarter}，实际 {gap}。");
        }
    }

    [Fact]
    public void Analyze_ReportsSectionTempos_ForDiagnostics()
    {
        var signal = SynthesizeClicks(120, 20);
        var result = BpmAnalyzer.Analyze(signal, SampleRate);

        Assert.Equal(18, result.SectionTempos.Count);
        Assert.Equal(9, result.SectionCount);
    }

    [Fact]
    public void Analyze_HalfTimeReading_IsHalfOfFullTime()
    {
        var signal = SynthesizeClicks(120, 20);
        var result = BpmAnalyzer.Analyze(signal, SampleRate);

        Assert.True(result.Bpm > 0);
        Assert.Equal(result.Bpm / 2.0, result.HalfTimeBpm, 2);
        Assert.NotEmpty(result.HalfTimeBeatGrid);
    }

    [Fact]
    public void Analyze_AliasTempo_MatchesHalfOfTrueTempoWhenAboveSearchRange()
    {
        var bpm = 210.0;
        var signal = SynthesizeClicks(bpm, 24);
        var result = BpmAnalyzer.Analyze(signal, SampleRate);

        // 真实速度超出专利 82~164 BPM 的搜索范围时，别名速度应接近真实速度的一半。
        Assert.True(result.FoldUpApplied);
        Assert.True(Math.Abs(result.AliasedBpm - bpm / 2.0) < 2.0,
            $"别名速度 {result.AliasedBpm} 应接近 {bpm / 2.0}。");
    }

    [Theory]
    [InlineData(90)]
    [InlineData(120)]
    [InlineData(180)]
    [InlineData(240)]
    public void Analyze_BeatGrid_IsNeverEmptyAndAlignedWithQuarterNotes(double bpm)
    {
        var signal = SynthesizeClicks(bpm, 20);
        var result = BpmAnalyzer.Analyze(signal, SampleRate);

        // 拍点网格是给制谱对齐用的，速度测出来却给不出网格是不可接受的。
        Assert.NotEmpty(result.BeatGrid);
        Assert.NotEmpty(result.HalfTimeBeatGrid);

        var quarter = 60.0 / bpm;
        for (var i = 1; i < result.BeatGrid.Count; i++)
        {
            var gap = result.BeatGrid[i] - result.BeatGrid[i - 1];
            Assert.True(Math.Abs(gap - quarter) < quarter * 0.01,
                $"相邻拍点间隔应接近 {quarter}，实际 {gap}。");
        }
    }

    [Fact]
    public void Trust_RelativeDifference_AllowsHalfAndDoubleTime()
    {
        // 半速/双速必须能对上：120 与 60、120 与 240 都是同一段音乐的不同读法。
        Assert.True(BpmTrustEvaluator.RelativeDifference(120, 60) < 0.01);
        Assert.True(BpmTrustEvaluator.RelativeDifference(120, 240) < 0.01);
        Assert.True(BpmTrustEvaluator.RelativeDifference(60, 120) < 0.01);
        Assert.True(BpmTrustEvaluator.RelativeDifference(120, 118) < 2.0);

        // 不成幂次关系时差异必须明显偏大。
        Assert.True(BpmTrustEvaluator.RelativeDifference(128, 117) > 5.0);
    }

    [Fact]
    public void Trust_Failed_WhenNoTempoDetected()
    {
        // 全静音输入没有速度可言，应判为失败而不是低置信度。
        var silent = new double[SampleRate * 3];
        var result = BpmAnalyzer.Analyze(silent, SampleRate);
        var assessment = BpmTrustEvaluator.Evaluate(result, result.CrossTempoBpm);

        Assert.Equal(BpmTrustLevel.Failed, assessment.TrustLevel);
        Assert.Equal(0, assessment.Bpm);
        Assert.NotEmpty(assessment.Warnings);
    }

    [Fact]
    public void Trust_High_ForStableClearlySupportedTempo()
    {
        // 稳定、证据充分的合成信号应当给出高可信。
        var signal = SynthesizeClicks(120, 30);
        var result = BpmAnalyzer.Analyze(signal, SampleRate);
        var assessment = BpmTrustEvaluator.Evaluate(result, result.CrossTempoBpm);

        Assert.True(result.Bpm > 0);
        Assert.True(assessment.GridHitRate > 0.25, $"网格命中率应有一定支持，实际 {assessment.GridHitRate}。");
        Assert.True(assessment.ValidBeatIntervals >= BpmTrustEvaluator.GoodValidBeatIntervals,
            $"有效节拍间隔应充足，实际 {assessment.ValidBeatIntervals}。");
        Assert.NotEqual(BpmTrustLevel.Failed, assessment.TrustLevel);
        Assert.NotEqual(BpmTrustLevel.Low, assessment.TrustLevel);
    }

    [Fact]
    public void Trust_Low_WhenBeatIntervalsAreTooFew()
    {
        // 只有极少的节拍间隔时，样本不足以支撑速度结论，应降级为低可信。
        var result = new BpmAnalysisResult
        {
            Bpm = 120,
            BeatGrid = new[] { 0.0, 0.5, 1.0, 1.5 },
        };

        var assessment = BpmTrustEvaluator.Evaluate(result, 0);

        Assert.Equal(BpmTrustLevel.Low, assessment.TrustLevel);
        Assert.True(assessment.ValidBeatIntervals < BpmTrustEvaluator.MinimumValidBeatIntervals);
        Assert.NotEmpty(assessment.Warnings);
    }

    [Fact]
    public void Trust_VariableTempo_WhenSectionTemposDiverge()
    {
        // 各区段速度大幅分散时，应提示这首曲子可能不适合使用单一 BPM，
        // 而不是简单地判为「低可信」。
        var tempos = new List<double>();
        for (var i = 0; i < 18; i++)
        {
            tempos.Add(i % 2 == 0 ? 120.0 : 200.0);
        }

        var result = new BpmAnalysisResult
        {
            Bpm = 120,
            SectionTempos = tempos,
            BeatGrid = Enumerable.Range(0, 64).Select(i => i * 0.5).ToArray(),
        };

        var assessment = BpmTrustEvaluator.Evaluate(result, 120);

        Assert.Equal(BpmTrustLevel.VariableTempo, assessment.TrustLevel);
        Assert.NotEmpty(assessment.Warnings);
    }

    [Fact]
    public void Analyze_ReportsCrossDetectorTempo_ForIndependentValidation()
    {
        // 第二条独立路径（起音自相关）必须给出结果，否则交叉校验无从谈起。
        var signal = SynthesizeClicks(120, 30);
        var result = BpmAnalyzer.Analyze(signal, SampleRate);

        Assert.True(result.CrossTempoBpm > 0, "自相关路径应给出速度。");

        // 两条路径应当落在同一拍点层级（允许半速/双速）。
        var difference = BpmTrustEvaluator.RelativeDifference(result.Bpm, result.CrossTempoBpm);
        Assert.True(difference < 25.0, $"两条路径差异过大：{difference}%。");
    }

    [Fact]
    public void Trust_RecommendedBpm_FollowsTrustLevel()
    {
        // 证据充分时应给出建议值，且等于测得的速度。
        var signal = SynthesizeClicks(120, 30);
        var result = BpmAnalyzer.Analyze(signal, SampleRate);
        var assessment = BpmTrustEvaluator.Evaluate(result, result.CrossTempoBpm);

        Assert.NotEqual(BpmTrustLevel.Failed, assessment.TrustLevel);
        Assert.NotEqual(BpmTrustLevel.Low, assessment.TrustLevel);
        Assert.Equal(assessment.Bpm, assessment.RecommendedBpm, 2);

        // 样本不足时不给建议值：证据不足以支撑任何速度结论。
        var sparse = new BpmAnalysisResult
        {
            Bpm = 120,
            BeatGrid = new[] { 0.0, 0.5, 1.0, 1.5 },
        };

        var sparseAssessment = BpmTrustEvaluator.Evaluate(sparse, 0);
        Assert.Equal(BpmTrustLevel.Low, sparseAssessment.TrustLevel);
        Assert.Equal(0, sparseAssessment.RecommendedBpm);
    }

    [Fact]
    public void Trust_RecommendedBpm_FollowsChartTempoConvention()
    {
        // 测得的速度超出制谱惯例区间时，建议改用半速或双速读法。
        // 这是制谱惯例：游戏谱面的 BPM 通常落在 100~200 之间。
        var options = new BpmAnalysisOptions
        {
            ChartTempoLowThreshold = 90.0,
            ChartTempoHighThreshold = 220.0,
        };

        // 太快 -> 建议半速。
        var fast = new BpmAnalysisResult
        {
            Bpm = 320,
            BeatGrid = Enumerable.Range(0, 64).Select(i => i * 0.1875).ToArray(),
            SectionTempos = new[] { 320.0 },
            TransientPositions = Enumerable.Range(0, 64).Select(i => i * 0.1875).ToArray(),
            TransientStrengths = Enumerable.Repeat(1.0, 64).ToArray(),
        };

        var fastAssessment = BpmTrustEvaluator.Evaluate(fast, 320, options);
        Assert.Equal(160.0, fastAssessment.RecommendedBpm, 2);
        Assert.Equal(-1, fastAssessment.RecommendedLevel);

        // 太慢 -> 建议双速。
        var slow = new BpmAnalysisResult
        {
            Bpm = 82,
            BeatGrid = Enumerable.Range(0, 64).Select(i => i * 0.7317).ToArray(),
            SectionTempos = new[] { 82.0 },
            TransientPositions = Enumerable.Range(0, 64).Select(i => i * 0.7317).ToArray(),
            TransientStrengths = Enumerable.Repeat(1.0, 64).ToArray(),
        };

        var slowAssessment = BpmTrustEvaluator.Evaluate(slow, 82, options);
        Assert.Equal(164.0, slowAssessment.RecommendedBpm, 2);
        Assert.Equal(1, slowAssessment.RecommendedLevel);

        // 区间内 -> 保持全速。
        var middle = new BpmAnalysisResult
        {
            Bpm = 128,
            BeatGrid = Enumerable.Range(0, 64).Select(i => i * 0.46875).ToArray(),
            SectionTempos = new[] { 128.0 },
            TransientPositions = Enumerable.Range(0, 64).Select(i => i * 0.46875).ToArray(),
            TransientStrengths = Enumerable.Repeat(1.0, 64).ToArray(),
        };

        var middleAssessment = BpmTrustEvaluator.Evaluate(middle, 128, options);
        Assert.Equal(128.0, middleAssessment.RecommendedBpm, 2);
        Assert.Equal(0, middleAssessment.RecommendedLevel);
    }

    [Fact]
    public void Analyze_CandidateMargin_IsReported()
    {
        var signal = SynthesizeClicks(120, 30);
        var result = BpmAnalyzer.Analyze(signal, SampleRate);

        Assert.True(result.CandidateMargin >= 0);
        Assert.True(result.CandidateMargin <= 1);
    }

    [Fact]
    public void Options_Defaults_FollowPatentConstants()
    {
        var options = new BpmAnalysisOptions();

        Assert.Equal(30.0, options.InitialDetectionRatio);
        Assert.Equal(1.2, options.DetectionRatioDivisor);
        Assert.Equal(16, options.TransientWindowSize);
        Assert.Equal(9, options.EnergySmoothingWindow);
        Assert.Equal(82.0, options.MinTempo);
        Assert.Equal(164.0, options.MaxTempo);
        Assert.Equal(0.1, options.TempoStep);
        Assert.Equal(8, options.MaskMeasures);
        Assert.Equal(0.10, options.OpeningWidthRatio);
        Assert.Equal(40, options.PhaseIncrements);
        Assert.Equal(9, options.SectionCount);
        Assert.Equal(0.20, options.AliasIntervalTolerance);
        Assert.Equal(0.53, options.AliasFoldUpRatio);
        Assert.Equal(2, options.BeatMapMeasures);
        Assert.Equal(0.25, options.BeatMapFillRatio);
        Assert.Equal(1.5, options.BeatMapInterpolationFactor);
    }
}
