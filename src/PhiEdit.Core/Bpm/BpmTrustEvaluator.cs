namespace PhiEdit.Core.Bpm;

/// <summary>
/// 把一次分析得到的零散指标汇总成 <see cref="BpmAssessment"/>。
///
/// 判定规则来自对 298 首真实音频的批量实测与联网核对：
/// 单一指标无法判定速度是否可靠（网格命中率 27.9% 的《打ち上げ花火》
/// 与公开的 96 BPM 几乎完全一致，而命中率高的曲子同样可能有歧义），
/// 因此由五个指标共同决定可信等级：
///
/// 1. 有效性（硬性条件）：解码失败、没有有效采样、速度为 0、
///    有效节拍间隔不足 16 个时直接判为失败；
/// 2. 局部速度稳定性：把整首音乐按候选节拍切成窗口，
///    取各窗口速度中位数的相对 MAD；
/// 3. 独立算法一致性：遮罩搜索与起音自相关两条路径的结果差异
///    （允许半速/双速归一化）；
/// 4. 最佳候选与次佳候选的分差：两个周期解释势均力敌时应当降级；
/// 5. 网格命中率：拍点网格与瞬态的匹配程度。
///
/// 另外，速度本身在变（局部速度离散很大）时给出 VariableTempo，
/// 这不是失败，而是提示这首歌可能不适合使用单一 BPM。
/// </summary>
public static class BpmTrustEvaluator
{
    /// <summary>有效节拍间隔数量的下限（低于此值不予采信）。</summary>
    public const int MinimumValidBeatIntervals = 16;

    /// <summary>可信的节拍间隔数量（达到此值视为证据充分）。</summary>
    public const int GoodValidBeatIntervals = 32;

    /// <summary>
    /// 评估一次分析结果。
    /// </summary>
    /// <param name="result">分析结果。</param>
    /// <param name="crossTempo">第二条独立路径（起音自相关）给出的速度，0 表示没有结果。</param>
    public static BpmAssessment Evaluate(BpmAnalysisResult result, double crossTempo)
    {
        return Evaluate(result, crossTempo, new BpmAnalysisOptions());
    }

    /// <summary>
    /// 评估一次分析结果。
    /// </summary>
    /// <param name="result">分析结果。</param>
    /// <param name="crossTempo">第二条独立路径（起音自相关）给出的速度，0 表示没有结果。</param>
    /// <param name="options">分析参数，提供制谱惯例区间的阈值。</param>
    public static BpmAssessment Evaluate(BpmAnalysisResult result, double crossTempo, BpmAnalysisOptions options)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(options);
        var _options = options;

        var warnings = new List<string>();

        // 网格命中率：拍点网格上有多少比例的拍点真的对应着瞬态。
        var gridHitRate = ComputeGridHitRate(result);

        // 局部速度变化：各区段速度相对其中位数的稳健离散度。
        var localVariation = ComputeLocalTempoVariation(result, out var isVariableTempo);

        // 独立算法差异：允许半速/双速的归一化比较。
        double? algorithmDifference = null;
        if (result.Bpm > 0 && crossTempo > 0)
        {
            algorithmDifference = RelativeDifference(result.Bpm, crossTempo);
        }

        // 有效节拍间隔数量：拍点网格给出的间隔数。
        var validIntervals = Math.Max(0, result.BeatGrid.Count - 1);

        // 最佳候选分差：最佳与次佳候选的相对差距。
        var candidateMargin = result.CandidateMargin * 100.0;

        // ---- 硬性条件 ----
        if (result.Bpm <= 0 || !double.IsFinite(result.Bpm))
        {
            return new BpmAssessment
            {
                Bpm = 0,
                RecommendedBpm = 0,
                TrustLevel = BpmTrustLevel.Failed,
                GridHitRate = gridHitRate,
                LocalTempoVariation = localVariation,
                AlgorithmDifference = algorithmDifference,
                CandidateMargin = candidateMargin,
                ValidBeatIntervals = validIntervals,
                Warnings = new[] { "未能从这段音频中确定速度。" },
            };
        }

        if (validIntervals < MinimumValidBeatIntervals)
        {
            warnings.Add($"有效节拍间隔只有 {validIntervals} 个，样本不足以支撑速度结论。");
            return new BpmAssessment
            {
                Bpm = result.Bpm,
                RecommendedBpm = 0,
                TrustLevel = BpmTrustLevel.Low,
                GridHitRate = gridHitRate,
                LocalTempoVariation = localVariation,
                AlgorithmDifference = algorithmDifference,
                CandidateMargin = candidateMargin,
                ValidBeatIntervals = validIntervals,
                Warnings = warnings,
            };
        }

        // ---- 速度在变 ----
        // 局部速度离散远超正常范围，且各区段速度确实在分散，
        // 说明这首曲子本身有变速，不适合用单一 BPM。
        if (isVariableTempo)
        {
            warnings.Add("检测到明显的速度变化，这首曲子可能不适合使用单一 BPM。");
            return new BpmAssessment
            {
                Bpm = result.Bpm,
                RecommendedBpm = result.Bpm,
                TrustLevel = BpmTrustLevel.VariableTempo,
                GridHitRate = gridHitRate,
                LocalTempoVariation = localVariation,
                AlgorithmDifference = algorithmDifference,
                CandidateMargin = candidateMargin,
                ValidBeatIntervals = validIntervals,
                Warnings = warnings,
            };
        }

        // ---- 综合判断 ----
        // 各项指标分三档：高（好）、中（可）、低（差）。
        var gridScore = gridHitRate >= 0.45 ? 2 : gridHitRate >= 0.25 ? 1 : 0;
        var variationScore = localVariation <= 0.5 ? 2 : localVariation <= 1.5 ? 1 : 0;
        var algorithmScore = algorithmDifference is null
            ? 1
            : algorithmDifference <= 1.0 ? 2 : algorithmDifference <= 3.0 ? 1 : 0;
        var marginScore = candidateMargin >= 15.0 ? 2 : candidateMargin >= 5.0 ? 1 : 0;
        var intervalScore = validIntervals >= GoodValidBeatIntervals ? 2 : 1;

        var total = gridScore + variationScore + algorithmScore + marginScore + intervalScore;

        // 各单项也要能单独把结果拉低：某一处严重不一致时不能仅凭其它项给出高可信。
        if (algorithmScore == 0)
        {
            warnings.Add($"两套独立算法给出的速度相差 {algorithmDifference:0.0}%，存在分歧。");
        }

        if (variationScore == 0)
        {
            warnings.Add($"各区段测得的速度离散较大（{localVariation:0.0}%）。");
        }

        if (marginScore == 0)
        {
            warnings.Add("存在多个势均力敌的候选周期，速度解释存在歧义。");
        }

        var trust = total switch
        {
            >= 9 => BpmTrustLevel.High,
            >= 6 => BpmTrustLevel.Medium,
            _ => BpmTrustLevel.Low,
        };

        // 即便总分很高，只要有一项严重问题，就降一级。
        if (trust == BpmTrustLevel.High &&
            (algorithmScore == 0 || variationScore == 0 || marginScore == 0))
        {
            trust = BpmTrustLevel.Medium;
        }

        if (trust == BpmTrustLevel.Low)
        {
            warnings.Add("未能可靠确定 BPM，检测到多个可能的节奏周期，请手动确认。");
        }

        // ---- 建议用于制谱的速度 ----
        //
        // 测得的速度落在制谱惯例区间（默认 90~220 BPM）之外时，
        // 多半是被检出了一层更细或更粗的拍点层，此时建议换一层读法：
        // 太快就取半速，太慢就取双速。
        //
        // 这个判断依据的是制谱惯例而非测量，因此只在可信度不低于中等时生效——
        // 低可信的结果本来就不该再叠加一层推测。
        //
        // 低可信时完全不给建议值：基准集上低可信组只有 4/14 是对的，
        // 给一个数字等于误导。按「未能可靠确定」的措辞提示即可，
        // 测得的数值仍由全速/半速两行并列呈现。
        var recommendedBpm = result.Bpm;
        var recommendedLevel = 0;

        if (trust == BpmTrustLevel.Low || trust == BpmTrustLevel.Failed)
        {
            recommendedBpm = 0;
        }
        else if (result.Bpm > _options.ChartTempoHighThreshold)
        {
            recommendedBpm = Math.Round(result.Bpm / 2.0, 2);
            recommendedLevel = -1;
        }
        else if (result.Bpm < _options.ChartTempoLowThreshold)
        {
            recommendedBpm = Math.Round(result.Bpm * 2.0, 2);
            recommendedLevel = 1;
        }

        return new BpmAssessment
        {
            Bpm = result.Bpm,
            RecommendedBpm = recommendedBpm,
            RecommendedLevel = recommendedLevel,
            TrustLevel = trust,
            GridHitRate = gridHitRate,
            LocalTempoVariation = localVariation,
            AlgorithmDifference = algorithmDifference,
            CandidateMargin = candidateMargin,
            ValidBeatIntervals = validIntervals,
            Warnings = warnings,
        };
    }

    /// <summary>
    /// 网格命中率：拍点网格上有多少比例的拍点真的对应着一个瞬态。
    /// 这是「证据强度」指标，不是通过/不通过的开关。
    /// </summary>
    private static double ComputeGridHitRate(BpmAnalysisResult result)
    {
        var grid = result.BeatGrid;
        var transients = result.TransientPositions;
        if (grid.Count == 0 || transients.Count == 0)
        {
            return 0;
        }

        // 容差取一个固定的时间窗（约 ±60ms），与「起音有多宽」无关，
        // 只反映网格与起音的时间吻合程度。
        const double tolerance = 0.06;

        var hit = 0;
        foreach (var point in grid)
        {
            var lo = 0;
            var hi = transients.Count - 1;
            while (lo <= hi)
            {
                var mid = (lo + hi) / 2;
                if (transients[mid] < point - tolerance)
                {
                    lo = mid + 1;
                }
                else if (transients[mid] > point + tolerance)
                {
                    hi = mid - 1;
                }
                else
                {
                    hit++;
                    break;
                }
            }
        }

        return hit / (double)grid.Count;
    }

    /// <summary>
    /// 局部速度变化：各区段速度相对其中位数的稳健离散度（百分比）。
    ///
    /// 用相对 MAD 而非标准差，是为了不被个别错误区段带偏。
    /// 计算前先按半速/双速归一化，否则 120 与 240 会被误判成速度在变。
    /// </summary>
    private static double ComputeLocalTempoVariation(BpmAnalysisResult result, out bool isVariableTempo)
    {
        isVariableTempo = false;

        var tempos = result.SectionTempos.Where(t => double.IsFinite(t) && t > 0).ToArray();
        if (tempos.Length < 4)
        {
            return 0;
        }

        // 归一化到与中位数同一层级（允许 2 的幂次换算）。
        var median = Median(tempos);
        var normalized = tempos.Select(t => NormalizeTo(t, median)).ToArray();
        var normalizedMedian = Median(normalized);

        var deviations = normalized.Select(t => Math.Abs(t - normalizedMedian)).ToArray();
        var mad = Median(deviations);

        var variation = normalizedMedian > 0 ? 1.4826 * mad / normalizedMedian * 100.0 : 0;

        // 离散非常大时才认定为变速：普通曲子的区段速度本就有几 BPM 的抖动。
        isVariableTempo = variation > 8.0;

        return variation;
    }

    /// <summary>把速度归一化到参考速度所在的那一层（允许半速/双速）。</summary>
    private static double NormalizeTo(double tempo, double reference)
    {
        if (tempo <= 0 || reference <= 0)
        {
            return tempo;
        }

        var ratio = tempo / reference;

        // k 为负表示除以 2 的幂次（慢一层），为正表示乘以 2 的幂次（快一层）。
        // 注意不能用 1 << k：C# 里负位移会抛异常，会让慢一层的换算永远不生效。
        for (var k = -2; k <= 2; k++)
        {
            var factor = Math.Pow(2, k);
            if (Math.Abs(ratio / factor - 1) < 0.06)
            {
                return tempo / factor;
            }
        }

        return tempo;
    }


    /// <summary>
    /// 两套算法的相对差异（百分比），允许半速/双速的换算。
    /// 若两者不在同一拍点层级（既非同速也不差 2 的幂次），差异会明显偏大。
    /// </summary>
    public static double RelativeDifference(double a, double b)
    {
        if (!double.IsFinite(a) || !double.IsFinite(b) || a <= 0 || b <= 0)
        {
            return 100;
        }

        var best = double.MaxValue;
        for (var k = -2; k <= 2; k++)
        {
            // k 为负表示把 a 折半（慢一层），为正表示加倍（快一层）。
            // 不能写成 a / (1 << k)：C# 的负位移会抛异常，
            // 会让「a 比 b 慢一半」这种最常见的情况永远匹配不上。
            var scaled = a / Math.Pow(2, k);
            var difference = Math.Abs(scaled / b - 1) * 100.0;
            if (difference < best)
            {
                best = difference;
            }
        }

        return best;
    }

    private static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        var sorted = values.OrderBy(v => v).ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) * 0.5;
    }
}
