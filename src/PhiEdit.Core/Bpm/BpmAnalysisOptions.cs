namespace PhiEdit.Core.Bpm;

/// <summary>瞬态检测中「高度变化」的判据形式。</summary>
public enum TransientCriterion
{
    /// <summary>
    /// 峰谷比：高度变化超过「检测比 × 窗口谷值」，即专利正文的 30:1 形式。
    /// 谷值作基准会随段落响度自适应，但响亮段落谷值也高，容易漏拍。
    /// </summary>
    PeakTrough,

    /// <summary>
    /// 平均能量比：高度变化超过「检测比 × 窗口平均能量」，对应权利要求 5
    /// 「识别平均窗口内的平均能量，并据此确定预定值」。
    /// </summary>
    PeakAverage,
}

/// <summary>
/// BPM 分析参数。默认值取自专利 US 6,448,484 B1 的实施例描述，
/// 只有在专利明确给出数值的地方才写入常量，其余保持可配置。
/// </summary>
public sealed class BpmAnalysisOptions
{
    /// <summary>分析所用的最短音频时长（秒）。太短的片段没有足够的拍点可判。</summary>
    public double MinDurationSeconds { get; init; } = 4.0;

    /// <summary>STFT 的窗长（样本）。</summary>
    public int FftSize { get; init; } = 2048;

    /// <summary>STFT 的帧移（样本）。</summary>
    public int HopSize { get; init; } = 512;

    /// <summary>频带数量。专利 System 1 采用 256 带傅里叶变换。</summary>
    public int BandCount { get; init; } = 256;

    /// <summary>能量曲线的滑动平均宽度（元素）。专利块 108 为 9。</summary>
    public int EnergySmoothingWindow { get; init; } = 9;

    /// <summary>单频带能量包络的平滑时长（秒），对应参考实现中的半汉宁窗。</summary>
    public double BandSmoothingSeconds { get; init; } = 0.2;

    /// <summary>瞬态检测的扫描窗宽（元素）。专利块 112 为 16。</summary>
    public int TransientWindowSize { get; init; } = 16;

    /// <summary>
    /// 相邻瞬态之间的最小间距（帧）。同一次起音在平滑曲线上会形成一段隆起，
    /// 若不抑制，就会被记成多个相邻瞬态，把间隔统计打乱。
    /// </summary>
    public int TransientMinSeparation { get; init; } = 6;

    /// <summary>初始检测比。专利正文为 30:1，附图 FIG.1 标注为 50:1，此处取正文数值。</summary>
    public double InitialDetectionRatio { get; init; } = 30.0;

    /// <summary>瞬态数量不足时检测比的递减系数。专利块 124 为除以 1.2。</summary>
    public double DetectionRatioDivisor { get; init; } = 1.2;

    /// <summary>
    /// 检测比的下限。专利块 124 只说明除以 1.2 后重新扫描，未规定下限；
    /// 若不设下限，检测比会一路降到 1 以下，把噪声起伏也算成瞬态。
    /// </summary>
    public double DetectionRatioFloor { get; init; } = 1.0;

    /// <summary>
    /// FIG.3 贝斯段瞬态检测的检测比下限。贝斯段只用于判定别名速度是否需要翻倍，
    /// 需要的是拍级的干净脉冲，下限设得比全频带高。
    /// </summary>
    public double BassDetectionRatioFloor { get; init; } = 1.0;

    /// <summary>判定「瞬态数量充足」时假定的参考速度（专利为 82 BPM）。</summary>
    public double ReferenceTempo { get; init; } = 82.0;

    /// <summary>每小节要求的瞬态数量（专利为 4 个）。</summary>
    public int TransientsPerMeasure { get; init; } = 4;

    /// <summary>
    /// 是否用测出的别名速度重新折算「充足瞬态数」并再扫一遍。
    /// </summary>
    public bool RefineTransientCount { get; init; } = true;

    /// <summary>
    /// 谱面速度惯例区间的下限（ BPM）。低于此值时建议改用双速读法。
    ///
    /// 这是制谱惯例而非测量：游戏谱面的 BPM 通常落在 100~200 之间，
    /// 明显低于或高于这个区间的曲子多半是被检出了一层更细或更粗的拍点层。
    /// 例如 82 BPM 的检测值，制谱时往往写的是 164。
    /// </summary>
    public double ChartTempoLowThreshold { get; init; } = 90.0;

    /// <summary>
    /// 谱面速度惯例区间的上限（BPM）。高于此值时建议改用半速读法。
    ///
    /// 例如 224 BPM 的检测值，制谱时往往写的是 112。
    /// </summary>
    public double ChartTempoHighThreshold { get; init; } = 220.0;

    /// <summary>
    /// 是否按「音乐活跃度」分配遮罩区段。
    ///
    /// 按时长均分会让相当一部分区段落在前奏、尾奏、breakdown 等无声处，
    /// 白白浪费遮罩搜索的机会；按能量累积分区则让每个区段承载相同数量的
    /// 实际音乐内容。
    /// </summary>
    public bool WeightSectionsByEnergy { get; init; } = true;

    /// <summary>
    /// 二次扫描时「充足瞬态数」的折算系数：1 表示每个拍点一个瞬态，
    /// 2 表示每个八分音符一个瞬态。
    /// </summary>
    public double RefineTransientFactor { get; init; } = 1.0;

    /// <summary>每小节的拍数。</summary>
    public int BeatsPerMeasure { get; init; } = 4;

    /// <summary>候选速度下限（专利 FIG.2 为 82 BPM）。</summary>
    public double MinTempo { get; init; } = 82.0;

    /// <summary>候选速度上限（专利 FIG.2 为 164 BPM）。</summary>
    public double MaxTempo { get; init; } = 164.0;

    /// <summary>候选速度步进（专利为 0.1 BPM）。</summary>
    public double TempoStep { get; init; } = 0.1;

    /// <summary>速度测试遮罩长度（小节数）。专利块 132 为 8 小节。</summary>
    public int MaskMeasures { get; init; } = 8;

    /// <summary>遮罩开口宽度占间隔的比例。专利为 10%。</summary>
    public double OpeningWidthRatio { get; init; } = 0.10;

    /// <summary>遮罩滑动的相位增量数。专利块 136 为 40。</summary>
    public int PhaseIncrements { get; init; } = 40;

    /// <summary>参与速度搜索的文件区段数。专利 FIG.2 为 9。</summary>
    public int SectionCount { get; init; } = 9;

    /// <summary>倍频判定的时间容差（专利为八分音符间隔的 20%）。</summary>
    public double AliasIntervalTolerance { get; init; } = 0.20;

    /// <summary>触发倍频修正的占比阈值（专利为 53%）。</summary>
    public double AliasFoldUpRatio { get; init; } = 0.53;

    /// <summary>
    /// 加强判据：折叠上升箱的权重需要超过参照箱的多少倍才认定需要翻倍。
    /// </summary>
    public double AliasFoldUpDominance { get; init; } = 1.5;

    /// <summary>
    /// 加强判据：折叠上升箱占比至少要达到多少才认定需要翻倍。
    /// </summary>
    public double AliasMinimumFoldRatio { get; init; } = 0.15;

    /// <summary>低频能量带的上限频率（Hz），用于专利 FIG.3 的贝斯段分析。</summary>
    public double BassUpperFrequency { get; init; } = 200.0;

    /// <summary>低频能量带的下限频率（Hz）。</summary>
    public double BassLowerFrequency { get; init; } = 20.0;

    /// <summary>低频能量带的能量向量度量方式。</summary>
    public BandEnergyMode BassEnergyMode { get; init; } = BandEnergyMode.Power;

    /// <summary>频带自适应归一化的方式。</summary>
    public BandNormalizationMode BandNormalization { get; init; } = BandNormalizationMode.None;

    /// <summary>频带自适应归一化所用的滑动均值时长（秒）。</summary>
    public double BandNormalizationSeconds { get; init; } = 0.5;

    /// <summary>节拍图遮罩长度（小节数）。专利 FIG.4 为 2 小节。</summary>
    public int BeatMapMeasures { get; init; } = 2;

    /// <summary>节拍图遮罩的填充率阈值（专利为 25%）。</summary>
    public double BeatMapFillRatio { get; init; } = 0.25;

    /// <summary>节拍图插值触发倍数（专利为 1.5 倍八分音符间隔）。</summary>
    public double BeatMapInterpolationFactor { get; init; } = 1.5;

    /// <summary>是否剔除首尾静音。</summary>
    public bool TrimSilence { get; init; } = true;

    /// <summary>首尾静音判定阈值（相对于峰值能量的比例）。</summary>
    public double SilenceThreshold { get; init; } = 0.02;

    /// <summary>瞬态峰值相对于全局峰值的下限，低于此值不计入瞬态（抑制噪声）。</summary>
    public double MinTransientPeakRatio { get; init; } = 0.02;

    /// <summary>瞬态检测的高度变化判据形式。</summary>
    public TransientCriterion TransientCriterion { get; init; } = TransientCriterion.PeakTrough;

    /// <summary>峰谷比判据下，谷底相对于窗口峰值的下限，避免比值因零值而发散。</summary>
    public double TransientTroughFloorRatio { get; init; } = 0.001;

    /// <summary>
    /// 在进入算法前拒绝会引发死循环、除零或失控内存分配的参数。
    /// 默认值全部满足这些约束；自定义配置失败时明确报错而不是挂住后台线程。
    /// </summary>
    internal void Validate()
    {
        Require(FftSize is >= 2 and <= 1_048_576, nameof(FftSize));
        Require(HopSize > 0 && HopSize <= FftSize, nameof(HopSize));
        Require(BandCount is > 0 and <= 65536, nameof(BandCount));
        Require(EnergySmoothingWindow > 0, nameof(EnergySmoothingWindow));
        RequirePositiveFinite(BandSmoothingSeconds, nameof(BandSmoothingSeconds));
        Require(TransientWindowSize > 0, nameof(TransientWindowSize));
        Require(TransientMinSeparation >= 0, nameof(TransientMinSeparation));
        RequirePositiveFinite(InitialDetectionRatio, nameof(InitialDetectionRatio));
        Require(DetectionRatioDivisor > 1, nameof(DetectionRatioDivisor));
        RequirePositiveFinite(DetectionRatioFloor, nameof(DetectionRatioFloor));
        RequirePositiveFinite(BassDetectionRatioFloor, nameof(BassDetectionRatioFloor));
        RequirePositiveFinite(ReferenceTempo, nameof(ReferenceTempo));
        Require(TransientsPerMeasure > 0, nameof(TransientsPerMeasure));
        RequirePositiveFinite(RefineTransientFactor, nameof(RefineTransientFactor));
        RequirePositiveFinite(ChartTempoLowThreshold, nameof(ChartTempoLowThreshold));
        RequirePositiveFinite(ChartTempoHighThreshold, nameof(ChartTempoHighThreshold));
        Require(ChartTempoHighThreshold > ChartTempoLowThreshold, nameof(ChartTempoHighThreshold));
        RequirePositiveFinite(MinTempo, nameof(MinTempo));
        RequirePositiveFinite(MaxTempo, nameof(MaxTempo));
        Require(MaxTempo >= MinTempo, nameof(MaxTempo));
        RequirePositiveFinite(TempoStep, nameof(TempoStep));
        Require(MaskMeasures > 0, nameof(MaskMeasures));
        Require(OpeningWidthRatio is > 0 and < 1, nameof(OpeningWidthRatio));
        Require(PhaseIncrements > 0, nameof(PhaseIncrements));
        Require(SectionCount is > 0 and <= 1024, nameof(SectionCount));
        RequirePositiveFinite(BassUpperFrequency, nameof(BassUpperFrequency));
        RequirePositiveFinite(BassLowerFrequency, nameof(BassLowerFrequency));
        Require(BassUpperFrequency > BassLowerFrequency, nameof(BassUpperFrequency));
        RequirePositiveFinite(BandNormalizationSeconds, nameof(BandNormalizationSeconds));
        Require(BeatMapMeasures > 0, nameof(BeatMapMeasures));
        RequirePositiveFinite(BeatMapInterpolationFactor, nameof(BeatMapInterpolationFactor));
        RequirePositiveFinite(SilenceThreshold, nameof(SilenceThreshold));
        RequirePositiveFinite(MinTransientPeakRatio, nameof(MinTransientPeakRatio));
        RequirePositiveFinite(TransientTroughFloorRatio, nameof(TransientTroughFloorRatio));
        Require(MinDurationSeconds >= 0 && double.IsFinite(MinDurationSeconds), nameof(MinDurationSeconds));

        static void Require(bool condition, string name)
        {
            if (!condition)
            {
                throw new ArgumentOutOfRangeException(name, "BPM 分析参数超出有效范围。");
            }
        }

        static void RequirePositiveFinite(double value, string name) =>
            Require(double.IsFinite(value) && value > 0, name);
    }
}
