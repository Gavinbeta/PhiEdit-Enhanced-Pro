namespace PhiEdit.Core.Bpm;

/// <summary>BPM 分析结果。</summary>
public sealed class BpmAnalysisResult
{
    /// <summary>最终 BPM（已包含专利 FIG.3 的倍频修正）。</summary>
    public double Bpm { get; init; }

    /// <summary>倍频修正之前的「别名速度」。</summary>
    public double AliasedBpm { get; init; }

    /// <summary>是否触发了倍频修正（专利 FIG.3 块 174）。</summary>
    public bool FoldUpApplied { get; init; }

    /// <summary>置信度（0~1），由最佳速度与次优速度的分段得分差得到。</summary>
    public double Confidence { get; init; }

    /// <summary>检测到的拍点位置（秒，升序）。</summary>
    public IReadOnlyList<double> BeatPositions { get; init; } = Array.Empty<double>();

    /// <summary>
    /// 由最终 BPM 推出的四分音符拍点网格（秒，升序）。
    /// 网格相位取自检测到的第一个拍点，供制谱时把音符对齐到节拍。
    /// </summary>
    public IReadOnlyList<double> BeatGrid { get; init; } = Array.Empty<double>();

    /// <summary>检测到的瞬态位置（秒，升序）。</summary>
    public IReadOnlyList<double> TransientPositions { get; init; } = Array.Empty<double>();

    /// <summary>贝斯频带检测到的瞬态位置（秒，升序），用于展示倍频判定的依据。</summary>
    public IReadOnlyList<double> BassTransientPositions { get; init; } = Array.Empty<double>();

    /// <summary>倍频判定中「折叠上升箱」占贝斯瞬态总数的比例。</summary>
    public double FoldUpRatio { get; init; }

    /// <summary>倍频判定中「参照箱」（别名速度的四分音符间隔）占比。</summary>
    public double ReferenceRatio { get; init; }

    /// <summary>倍频判定中「半速箱」（别名速度的一半拍长）占比。</summary>
    public double HalfRatio { get; init; }

    /// <summary>参与统计的区段数。</summary>
    public int SectionCount { get; init; }

    /// <summary>各区段得出的速度（用于展示分歧程度）。</summary>
    public IReadOnlyList<double> SectionTempos { get; init; } = Array.Empty<double>();

    /// <summary>实际参与分析的音频时长（秒）。</summary>
    public double DurationSeconds { get; init; }

    /// <summary>最终采用的瞬态检测比。</summary>
    public double DetectionRatio { get; init; }

    /// <summary>瞬态总数。</summary>
    public int TransientCount { get; init; }

    /// <summary>平滑声音能量曲线（块 108 的输出），用于界面展示与诊断。</summary>
    public IReadOnlyList<double> EnergyCurve { get; init; } = Array.Empty<double>();

    /// <summary>贝斯频带的平滑能量曲线（FIG.3 块 160 的输出），用于界面展示与诊断。</summary>
    public IReadOnlyList<double> BassEnergyCurve { get; init; } = Array.Empty<double>();

    /// <summary>能量曲线每点对应的时长（秒）。</summary>
    public double EnergyFrameSeconds { get; init; }
}
