namespace PhiEdit.Core.Bpm;

/// <summary>BPM 分析结果。</summary>
public sealed class BpmAnalysisResult
{
    /// <summary>最终 BPM（已包含专利 FIG.3 的倍频修正）。</summary>
    public double Bpm { get; init; }

    /// <summary>倍频修正之前的「别名速度」。</summary>
    public double AliasedBpm { get; init; }

    /// <summary>
    /// 慢一层的读法（DJ half-time），即 <see cref="Bpm"/> 的一半。
    /// 同一段音乐既可以按全速理解，也可以按半速理解（例如 196 BPM 的曲子
    /// 也可以听成 98 BPM 的 half-time），两种读法都保留下来供界面切换。
    /// </summary>
    public double HalfTimeBpm { get; init; }

    /// <summary>是否触发了倍频修正（专利 FIG.3 块 174）。</summary>
    public bool FoldUpApplied { get; init; }

    /// <summary>
    /// 置信度（0~1），由最佳速度与次优速度的分段得分差得到。
    ///
    /// 注意：这个值在真实音乐上普遍只有 1%~5%，几乎没有区分度，
    /// 不能当作「检测置信度」展示给用户。真正的可信度由
    /// <see cref="BpmTrustEvaluator"/> 依据多个指标综合给出。
    /// </summary>
    public double Confidence { get; init; }

    /// <summary>最佳候选相对次佳候选的领先幅度（0~1）。</summary>
    public double CandidateMargin { get; init; }

    /// <summary>速度搜索里八分音符遮罩变体给出的候选速度。</summary>
    public double EighthVariantBpm { get; init; }

    /// <summary>速度搜索里四分音符遮罩变体给出的候选速度。</summary>
    public double QuarterVariantBpm { get; init; }

    /// <summary>
    /// 第二条独立路径（起音检测 + 自相关）测得的速度，0 表示没有结果。
    /// 仅用于交叉校验，不参与最终 BPM 的决定。
    /// </summary>
    public double CrossTempoBpm { get; init; }

    /// <summary>检测到的拍点位置（秒，升序）。</summary>
    public IReadOnlyList<double> BeatPositions { get; init; } = Array.Empty<double>();

    /// <summary>
    /// 由最终 BPM 推出的四分音符拍点网格（秒，升序）。
    /// 网格相位取自检测到的第一个拍点，供制谱时把音符对齐到节拍。
    /// </summary>
    public IReadOnlyList<double> BeatGrid { get; init; } = Array.Empty<double>();

    /// <summary>半速读法对应的四分音符拍点网格（秒，升序）。</summary>
    public IReadOnlyList<double> HalfTimeBeatGrid { get; init; } = Array.Empty<double>();

    /// <summary>检测到的瞬态位置（秒，升序）。</summary>
    public IReadOnlyList<double> TransientPositions { get; init; } = Array.Empty<double>();

    /// <summary>贝斯频带检测到的瞬态位置（秒，升序），用于展示倍频判定的依据。</summary>
    public IReadOnlyList<double> BassTransientPositions { get; init; } = Array.Empty<double>();

    /// <summary>每个瞬态的强度（窗口内的高度变化），与 <see cref="TransientPositions"/> 一一对应。</summary>
    public IReadOnlyList<double> TransientStrengths { get; init; } = Array.Empty<double>();

    /// <summary>每个贝斯瞬态的强度，与 <see cref="BassTransientPositions"/> 一一对应。</summary>
    public IReadOnlyList<double> BassTransientStrengths { get; init; } = Array.Empty<double>();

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

    /// <summary>
    /// 可信度评估结果。由分析流程一并产出，界面直接读取，
    /// 不必再自行拼装指标。
    /// </summary>
    public BpmAssessment Assessment { get; init; } = new() { TrustLevel = BpmTrustLevel.Failed };
}
