namespace PhiEdit.Core.Bpm;

/// <summary>
/// 专利 US 6,448,484 B1 的 System 4（附图 FIG.3）：判定别名速度是否需要翻倍。
///
/// 对应附图：
/// 块 160 重新执行块 100-108，但只使用最低的非直流频带，得到仅含贝斯频率的平滑能量曲线；
/// 块 162 在该曲线上再执行一次块 110-122，得到贝斯专属的瞬态位置数组；
/// 块 164 由相邻瞬态位置算出间距数组；
/// 块 166 统计落在当前 BPM 八分音符间隔 ±20% 范围内的间距数量，称为「折叠上升箱」；
/// 块 168 若折叠上升箱超过贝斯瞬态总数的 53%，则把别名 BPM 乘以 2 作为最终 BPM。
///
/// 为什么要翻倍：FIG.2 的搜索范围只有 82~164 BPM。真实速度若在这个范围内，
/// 搜索直接得到真值；真实速度更高时（比如 210 BPM），遮罩的八分音符变体
/// （开口间隔 30/A 秒）恰好与真实的四分音符脉冲重合，搜到的「别名速度」A
/// 只有真值的一半。此时「当前 BPM 的八分音符间隔」E = 30/A 正好等于真实的
/// 四分音符间隔，所以折叠上升箱里装的就是真实的四分音符脉冲。
///
/// 判据的稳健化：专利原判据是「折叠上升箱 > 贝斯瞬态总数的 53%」。
/// 实际音乐里贝斯频带同时含有八分音符事件与漏检，这些间隔会稀释占比，
/// 使原始计数判据难以触发。因此这里同时统计「参照箱」——落在 2E ±20% 内
/// （即别名速度下的四分音符间隔）的间隔数量：
/// 真实速度是别名速度的两倍时，脉冲落在 E 上，折叠上升箱显著多于参照箱；
/// 真实速度就是别名速度时，脉冲落在 2E 上，参照箱占优。
/// 两个箱子都按瞬态强度加权，鼓点这类强起音主导统计结果。
/// </summary>
internal sealed class AliasResolver
{
    private readonly BpmAnalysisOptions _options;

    public AliasResolver(BpmAnalysisOptions options)
    {
        _options = options;
    }

    /// <summary>倍频判定结果。</summary>
    public sealed class AliasResult
    {
        /// <summary>最终 BPM。</summary>
        public required double Bpm { get; init; }

        /// <summary>翻倍前的别名 BPM。</summary>
        public required double AliasedBpm { get; init; }

        /// <summary>是否执行了翻倍。</summary>
        public required bool Folded { get; init; }

        /// <summary>折叠上升箱占贝斯瞬态总数的比例。</summary>
        public required double FoldUpRatio { get; init; }

        /// <summary>参照箱（2E）占贝斯瞬态总数的比例。</summary>
        public required double ReferenceRatio { get; init; }

        /// <summary>半速箱（4E）占贝斯瞬态总数的比例。</summary>
        public required double HalfRatio { get; init; }

        /// <summary>慢一层的读法（DJ half-time），即最终速度的一半。</summary>
        public required double HalfTimeBpm { get; init; }
    }

    /// <summary>用瞬态间隔统计判定别名速度是否需要翻倍。</summary>
    public AliasResult Resolve(double aliasedBpm, double[] bassTransientTimes, double[] bassStrengths)
    {
        if (bassTransientTimes.Length < 2 || aliasedBpm <= 0)
        {
            return new AliasResult
            {
                Bpm = aliasedBpm,
                AliasedBpm = aliasedBpm,
                Folded = false,
                FoldUpRatio = 0,
                ReferenceRatio = 0,
                HalfRatio = 0,
                HalfTimeBpm = aliasedBpm,
            };
        }

        // 块 166：当前 BPM 的八分音符间隔。
        var eighthInterval = 30.0 / aliasedBpm;

        var foldUpWeight = 0.0;
        var referenceWeight = 0.0;
        var halfWeight = 0.0;
        var totalWeight = 0.0;

        for (var i = 1; i < bassTransientTimes.Length; i++)
        {
            var gap = bassTransientTimes[i] - bassTransientTimes[i - 1];
            var weight = bassStrengths.Length == bassTransientTimes.Length
                ? Math.Min(bassStrengths[i], bassStrengths[i - 1])
                : 1.0;

            totalWeight += weight;

            if (Math.Abs(gap - eighthInterval) <= eighthInterval * _options.AliasIntervalTolerance)
            {
                foldUpWeight += weight;
            }
            else if (Math.Abs(gap - 2 * eighthInterval) <= 2 * eighthInterval * _options.AliasIntervalTolerance)
            {
                referenceWeight += weight;
            }
            else if (Math.Abs(gap - 4 * eighthInterval) <= 4 * eighthInterval * _options.AliasIntervalTolerance)
            {
                halfWeight += weight;
            }
        }

        if (totalWeight <= 0)
        {
            totalWeight = bassTransientTimes.Length - 1;
            foldUpWeight = 0;
            referenceWeight = 0;
            halfWeight = 0;
            for (var i = 1; i < bassTransientTimes.Length; i++)
            {
                var gap = bassTransientTimes[i] - bassTransientTimes[i - 1];
                if (Math.Abs(gap - eighthInterval) <= eighthInterval * _options.AliasIntervalTolerance)
                {
                    foldUpWeight += 1;
                }
                else if (Math.Abs(gap - 2 * eighthInterval) <= 2 * eighthInterval * _options.AliasIntervalTolerance)
                {
                    referenceWeight += 1;
                }
                else if (Math.Abs(gap - 4 * eighthInterval) <= 4 * eighthInterval * _options.AliasIntervalTolerance)
                {
                    halfWeight += 1;
                }
            }
        }

        var foldRatio = foldUpWeight / totalWeight;
        var referenceRatio = referenceWeight / totalWeight;
        var halfRatio = halfWeight / totalWeight;

        // 块 168：折叠上升箱超过阈值即翻倍。
        // 加强判据：折叠上升箱明显多于参照箱，且占比达到最低要求时才翻倍，
        // 以免在音乐本身没有清晰四分脉冲时误判。
        var folded = foldRatio > _options.AliasFoldUpRatio ||
            (foldUpWeight > referenceWeight * _options.AliasFoldUpDominance &&
             foldRatio > _options.AliasMinimumFoldRatio);

        // 反过来，脉冲落在 4E 上说明真实速度是别名速度的一半。
        // 专利只处理了翻倍，这里补上对称的减半判定，让 82 BPM 以下的速度也能识别。
        var halved = !folded &&
            halfWeight > referenceWeight * _options.AliasFoldUpDominance &&
            halfWeight > foldUpWeight * _options.AliasFoldUpDominance &&
            halfRatio > _options.AliasMinimumFoldRatio;

        var bpm = aliasedBpm;
        if (folded)
        {
            bpm = aliasedBpm * 2;
        }
        else if (halved)
        {
            bpm = aliasedBpm / 2;
        }

        return new AliasResult
        {
            Bpm = bpm,
            AliasedBpm = aliasedBpm,
            Folded = folded,
            FoldUpRatio = foldRatio,
            ReferenceRatio = referenceRatio,
            HalfRatio = halfRatio,
            HalfTimeBpm = bpm / 2.0,
        };
    }
}
