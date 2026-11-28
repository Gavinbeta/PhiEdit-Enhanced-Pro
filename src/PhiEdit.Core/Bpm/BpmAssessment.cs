namespace PhiEdit.Core.Bpm;

/// <summary>
/// BPM 检测结果的可信等级。
///
/// 单一指标无法判定一个速度是否可靠：网格命中率高的曲子可能是对的，
/// 命中率低但两个独立算法一致、局部速度稳定的曲子同样可能是对的。
/// 因此可信度由多个指标共同决定，并额外区分「检测失败」与「速度在变」。
/// </summary>
public enum BpmTrustLevel
{
    /// <summary>检测失败：音频无法解码、没有有效采样，或找不到足够的节拍信息。</summary>
    Failed,

    /// <summary>低可信：出现多个竞争候选、局部速度不稳，或独立算法之间存在明显分歧。</summary>
    Low,

    /// <summary>中等可信：BPM 有一定证据支持，但存在少量不一致，建议人工确认。</summary>
    Medium,

    /// <summary>高可信：节拍稳定、网格匹配良好，独立算法结果一致，候选速度有明显优势。</summary>
    High,

    /// <summary>
    /// 速度在变：检测到明显的速度变化。这不是失败，而是提示这首歌可能不适合使用单一 BPM。
    /// </summary>
    VariableTempo,
}

/// <summary>
/// BPM 检测的可信度评估结果。
///
/// 由 <see cref="BpmTrustEvaluator"/> 依据多个独立指标生成，
/// 界面只应读取本对象，不直接解读算法内部的零散指标。
/// </summary>
public sealed class BpmAssessment
{
    /// <summary>测得的速度（全速读法）。</summary>
    public double Bpm { get; init; }

    /// <summary>半速读法（DJ half-time）的速度。</summary>
    public double HalfTimeBpm => Bpm / 2.0;

    /// <summary>双速读法的速度。</summary>
    public double DoubleTimeBpm => Bpm * 2.0;

    /// <summary>可信等级。</summary>
    public BpmTrustLevel TrustLevel { get; init; }

    /// <summary>拍点网格与检测到的瞬态的匹配程度（0~1）。</summary>
    public double GridHitRate { get; init; }

    /// <summary>局部速度变化（相对 MAD，百分比）。越小越稳定。</summary>
    public double LocalTempoVariation { get; init; }

    /// <summary>
    /// 两套独立算法结果的相对差异（百分比，已按半速/双速归一化）。
    /// 没有第二套算法时为 null。
    /// </summary>
    public double? AlgorithmDifference { get; init; }

    /// <summary>最佳候选相对次佳候选的领先幅度（百分比）。</summary>
    public double CandidateMargin { get; init; }

    /// <summary>有效节拍间隔的数量。</summary>
    public int ValidBeatIntervals { get; init; }

    /// <summary>
    /// 建议用于制谱的速度。为 0 表示没有可给出的建议
    /// （检测失败，或可信度不足以支撑任何速度结论）。
    ///
    /// 默认等于测得的全速速度。但制谱惯例上，游戏谱面的 BPM 通常落在
    /// 100~200 之间：测得的数值明显超出这个区间时，
    /// 多半是被检出了一层更细（偏快）或更粗（偏慢）的拍点层，
    /// 此时建议改用半速或双速读法。
    /// </summary>
    public double RecommendedBpm { get; init; }

    /// <summary>
    /// 建议读法相对全速的层级：-1 半速、0 全速、1 双速。
    /// </summary>
    public int RecommendedLevel { get; init; }

    /// <summary>提示信息（面向制谱用户，说明当前结果需要注意的地方）。</summary>
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}
