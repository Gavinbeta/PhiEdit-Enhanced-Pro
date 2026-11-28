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
