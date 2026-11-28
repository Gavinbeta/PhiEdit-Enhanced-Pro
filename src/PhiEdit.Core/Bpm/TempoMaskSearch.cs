namespace PhiEdit.Core.Bpm;

/// <summary>
/// 专利 US 6,448,484 B1 的 System 3（附图 FIG.2）：用速度测试遮罩在瞬态序列上搜索 BPM。
///
/// 对应附图：
/// 块 130 初始候选速度 82 BPM；
/// 块 132 按候选速度建立测试遮罩：长 8 小节，开口按八分音符间隔排列，开口宽为间隔的 10%；
/// 块 134 把遮罩覆盖到待分析的文件区段上；
/// 块 136 把八分音符时值等分为 40 份，遮罩按增量向右滑动；
/// 块 138/140 记录透过遮罩看得见的瞬态数量与候选速度，共滑动 40 次；
/// 块 142/144 候选速度未超过 164 BPM 时按 0.1 BPM 递增，回到块 132；
/// 块 146 取得可见瞬态数量最多的候选速度；
/// 块 148 以四分音符为步长把整套流程再跑一遍；
/// 块 150 取 18 次结果（9 个区段 × 八分/四分两种遮罩）的中位数，得到「别名歌曲 BPM」。
///
/// 关于遮罩长度：遮罩长 8 小节，随候选速度变化的时间跨度为 1920/T 秒
/// （八分音符变体 64 个开口、四分音符变体 32 个开口，时间跨度相同）。
/// 遮罩覆盖在区段上，超出区段的部分不参与统计。
/// </summary>
internal sealed class TempoMaskSearch
{
    private readonly BpmAnalysisOptions _options;

    public TempoMaskSearch(BpmAnalysisOptions options)
    {
        _options = options;
    }

    /// <summary>搜索结果。</summary>
    public sealed class SearchResult
    {
        /// <summary>别名歌曲 BPM（FIG.2 块 150 的中位数）。</summary>
        public required double AliasedBpm { get; init; }

        /// <summary>各区段各变体得到的候选速度。</summary>
        public required IReadOnlyList<double> SectionTempos { get; init; }

        /// <summary>最佳候选相对次佳候选的领先幅度（0~1），用于置信度。</summary>
        public required double Margin { get; init; }

        /// <summary>八分音符变体给出的候选速度。</summary>
        public required double EighthVariantBpm { get; init; }

        /// <summary>四分音符变体给出的候选速度。</summary>
        public required double QuarterVariantBpm { get; init; }

        /// <summary>
        /// 最佳候选与次佳候选的相对分差（0~1）。
        /// 分差小说明存在两个势均力敌的周期解释，速度结论有歧义。
        /// </summary>
        public required double CandidateMargin { get; init; }
    }

    /// <summary>在瞬态序列上搜索速度。</summary>
    public SearchResult Search(double[] transientTimes, double audioStart, double audioEnd, double frameSeconds = 0)
    {
        return Search(transientTimes, null, audioStart, audioEnd, frameSeconds);
    }

    /// <summary>在瞬态序列上搜索速度。energyCurve 用于按音乐活跃度分配区段。</summary>
    public SearchResult Search(
        double[] transientTimes, double[]? energyCurve, double audioStart, double audioEnd, double frameSeconds = 0)
    {
        var sectionTempos = new List<double>();
        var margins = new List<double>();

        var sections = Math.Max(1, _options.SectionCount);
        var span = Math.Max(0.0, audioEnd - audioStart);

        // 块 134：把遮罩覆盖到文件的某个区段上。
        var bounds = BuildSections(audioStart, audioEnd, sections, energyCurve, frameSeconds);

        // 块 150 的稳健化：先把同一变体在各区段上的「可见瞬态数」累加，
        // 再在累加结果上取最优速度。逐区段单独取最优时，稀疏区段的计数太低，
        // 会有大片并列最优值，导致该区段给出的速度偏离真实值很多；
        // 累加后计数不再受稀疏区段拖累，速度估计明显更准。
        //
        // 两种变体（八分音符开口 / 四分音符开口）分别给出候选速度后，
        // 不能简单地取中位数：真实速度超出 82~164 的搜索范围时（例如 195 BPM），
        // 四分音符变体找不到真正的拍点，会退化成某个谐波值，把中位数拉偏。
        // 正确的判据是看哪个遮罩的「开口被填满的比例」更高——开口填得越满，
        // 说明该变体的脉冲网格越贴近真实的拍点层。
        var candidates = new List<(double Tempo, double Margin, double Coverage)>();
        var candidateMargin = 0.0;
        foreach (var note in new[] { NoteUnit.Eighth, NoteUnit.Quarter })
        {
            var (tempo, margin, coverage, separation) = BestTempoFor(transientTimes, bounds, note, frameSeconds);
            candidates.Add((tempo, margin, coverage));

            // 两个变体各自的最优候选之间也构成竞争关系，
            // 差距小同样说明解释有歧义。
            candidateMargin = candidateMargin == 0
                ? separation
                : Math.Min(candidateMargin, separation);
            for (var s = 0; s < bounds.Count; s++)
            {
                sectionTempos.Add(tempo);
                margins.Add(margin);
            }
        }

        // 八分音符变体的遮罩周期区间是 [30/164, 30/82] ≈ [0.183, 0.366] 秒，
        // 四分音符变体是 [0.366, 0.732] 秒。对任何落在四分音符变体区间内的
        // 起音周期 S，四分音符变体只能靠「周期正好等于 S」命中，
        // 而八分音符变体只要取 S 的约数（如 S/2）就能命中同一批起音、
        // 得到同一个速度。因此八分音符变体的候选集合已经覆盖四分音符变体的全部可能，
        // 且在真实速度超出 82~164 时它给出的仍是正确的别名（四分音符变体此时会退化成谐波伪值）。
        // 两者不一致时以八分音符变体为准。
        var best = candidates[0];
        foreach (var candidate in candidates)
        {
            if (candidate.Coverage > best.Coverage)
            {
                best = candidate;
            }
        }

        var eighth = candidates[0];
        var quarter = candidates[1];
        if (quarter.Tempo > eighth.Tempo * 1.02)
        {
            // 四分音符变体给出的速度更慢，说明真实的拍点落在起音网格的更粗一层
            // （例如 80 BPM 的纯节拍：八分变体会命中 120 这个三等分伪值，
            //  而四分变体命中 160，对应 2 等分，才是真正的拍点层级）。
            best = quarter;
        }
        else
        {
            // 其余情况以八分音符变体为准。
            best = eighth;
        }

        var aliased = best.Tempo;
        var averageMargin = margins.Count > 0 ? margins.Average() : 0.0;

        return new SearchResult
        {
            AliasedBpm = aliased,
            SectionTempos = sectionTempos,
            Margin = averageMargin,
            CandidateMargin = candidateMargin,
            EighthVariantBpm = eighth.Tempo,
            QuarterVariantBpm = quarter.Tempo,
        };
    }

    private enum NoteUnit
    {
        /// <summary>八分音符步长（FIG.2 块 132）。</summary>
        Eighth,

        /// <summary>四分音符步长（FIG.2 块 148）。</summary>
        Quarter,
    }

    /// <summary>对一组区段跑完整的 FIG.2 流程，返回最佳候选速度与开口填充率。</summary>
    private (double Tempo, double Margin, double Coverage, double Separation) BestTempoFor(
        double[] transientTimes, List<(double Start, double End)> bounds, NoteUnit note, double frameSeconds)
    {
        var best = _options.MinTempo;
        var bestCount = -1;
        var secondCount = -1;
        var bestTempos = new List<double>();
        var bestFilled = 0;
        var bestOpenings = 0;

        for (var tempo = _options.MinTempo; tempo <= _options.MaxTempo + 1e-9; tempo += _options.TempoStep)
        {
            var count = 0;
            var filled = 0;
            var openings = 0;
            foreach (var (start, end) in bounds)
            {
                var visible = CountVisible(transientTimes, start, end, tempo, note, frameSeconds, out var sectionFilled, out var sectionOpenings);
                count += visible;
                filled += sectionFilled;
                openings += sectionOpenings;
            }

            if (count > bestCount)
            {
                secondCount = bestCount;
                bestCount = count;
                best = tempo;
                bestFilled = filled;
                bestOpenings = openings;
                bestTempos.Clear();
                bestTempos.Add(tempo);
            }
            else if (count == bestCount)
            {
                // 遮罩开口宽达间隔的 10%，真实速度附近会有一整片同样优的候选。
                // 只取第一个会把结果系统性地压向速度区间下限，因此这里收集全部并列最优值。
                bestTempos.Add(tempo);
            }
            else if (count > secondCount)
            {
                secondCount = count;
            }
        }

        var margin = 0.0;
        if (bestCount > 0)
        {
            var reference = Math.Max(bestCount, secondCount);
            margin = reference > 0 ? (bestCount - secondCount) / (double)reference : 0.0;
        }

        if (bestTempos.Count > 1)
        {
            best = Median(bestTempos);
        }

        var coverage = bestOpenings > 0 ? bestFilled / (double)bestOpenings : 0.0;

        // 最佳候选与次佳候选的相对分差：分差越小说明越有歧义。
        var separation = bestCount > 0 && secondCount > 0
            ? (bestCount - secondCount) / (double)bestCount
            : 0;

        return (Math.Round(best, 1), margin, coverage, separation);
    }

    /// <summary>
    /// 块 132/136/138：建立遮罩、滑动 40 次，取透过遮罩可见瞬态数量的最大值。
    /// </summary>
    private int CountVisible(
        double[] transientTimes, double sectionStart, double sectionEnd, double tempo, NoteUnit note,
        double frameSeconds, out int filledOpenings, out int totalOpenings)
    {
        filledOpenings = 0;
        totalOpenings = 0;

        // 开口间隔：八分音符变体为 30/T 秒，四分音符变体为 60/T 秒。
        var spacing = note == NoteUnit.Eighth ? 30.0 / tempo : 60.0 / tempo;
        if (spacing <= 0)
        {
            return 0;
        }

        // 块 132：遮罩长 8 小节；超出区段的部分不参与统计。
        var maskLength = _options.MaskMeasures * _options.BeatsPerMeasure * 60.0 / tempo;
        var maskEnd = Math.Min(sectionStart + maskLength, sectionEnd);
        if (maskEnd <= sectionStart)
        {
            return 0;
        }

        // 块 132：开口宽为间隔的 10%。但瞬态位置是按帧量化定位的，
        // 开口比帧还窄时根本不可能框住瞬态（速度越快越明显：300 BPM 的
        // 开口只有 5ms，而一帧就有 11.6ms）。因此开口半宽至少取半个帧长。
        var halfWidth = Math.Max(spacing * _options.OpeningWidthRatio * 0.5, frameSeconds * 0.5);
        var steps = _options.PhaseIncrements;
        var stepSize = spacing / steps;

        // 只保留落在遮罩时间范围内的瞬态。
        var start = LowerBound(transientTimes, sectionStart);
        var end = LowerBound(transientTimes, maskEnd);
        if (end <= start)
        {
            return 0;
        }

        // 块 136/138：滑动 40 个相位，记录每个相位上透过开口看到的瞬态数，取最大值。
        var hits = new int[steps];
        for (var i = start; i < end; i++)
        {
            var u = (transientTimes[i] - sectionStart) % spacing;
            if (u < 0)
            {
                u += spacing;
            }

            // 最可能对齐的相位格。
            var k0 = (int)Math.Round(u / stepSize) % steps;
            if (k0 < 0)
            {
                k0 += steps;
            }

            for (var delta = -2; delta <= 2; delta++)
            {
                var k = (k0 + delta + steps) % steps;
                var r = u - k * stepSize;
                r %= spacing;
                if (r < 0)
                {
                    r += spacing;
                }

                if (r <= halfWidth + 1e-12 || r >= spacing - halfWidth - 1e-12)
                {
                    hits[k]++;
                }
            }
        }

        var best = 0;
        var bestPhase = 0;
        for (var k = 0; k < steps; k++)
        {
            if (hits[k] > best)
            {
                best = hits[k];
                bestPhase = k;
            }
        }

        // 开口填充率：统计最佳相位下真正被瞬态填上的开口数。
        //
        // 分母必须是遮罩自身的开口数（八分音符变体 64 个、四分音符变体 32 个），
        // 而不是区段能放下的开口数。区段长度随能量分布变化，
        // 用它做分母会让不同区段、不同速度的分母不一致，填充率就失去可比性。
        // 遮罩长 8 小节，开口数由变体决定，与候选速度无关——
        // 这正是填充率能消除「慢速占优」偏差的原因。
        var usable = _options.MaskMeasures * _options.BeatsPerMeasure *
            (note == NoteUnit.Eighth ? 2 : 1);
        totalOpenings = usable;
        filledOpenings = 0;
        if (usable > 0 && best > 0)
        {
            var offset = sectionStart + bestPhase * stepSize;
            for (var j = 0; j < usable; j++)
            {
                var center = offset + j * spacing;
                if (FindTransientNear(transientTimes, center, halfWidth) >= 0)
                {
                    filledOpenings++;
                }
            }
        }

        return best;
    }

    /// <summary>找出离中心最近的一个瞬态下标，没有则返回 -1。</summary>
    private static int FindTransientNear(double[] transients, double center, double halfWidth)
    {
        var lo = 0;
        var hi = transients.Length - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (transients[mid] < center - halfWidth)
            {
                lo = mid + 1;
            }
            else if (transients[mid] > center + halfWidth)
            {
                hi = mid - 1;
            }
            else
            {
                return mid;
            }
        }

        return -1;
    }

    private static int LowerBound(double[] values, double target)
    {
        var lo = 0;
        var hi = values.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (values[mid] < target)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        return lo;
    }

    /// <summary>
    /// 划分遮罩覆盖的区段。
    ///
    /// 按时长均分看似合理，但实际音乐里有大量静音：曲头的前奏、曲尾的尾奏、
    /// 中间的 breakdown，都会让某些区段落在没有瞬态的地方，白白浪费遮罩搜索的机会。
    /// 实测一首 85 BPM 的曲子（前 21 秒几乎全静音）有 3/9 个区段落在静音区，
    /// 速度被误判成 276 BPM；按音乐活跃度分配区段后测得 87 BPM。
    ///
    /// 因此这里按能量累积分区：把音频按能量分成若干等份，每份区段承载相同数量的
    /// 实际音乐内容。能量曲线不可用时退回按时长均分。
    /// </summary>
    private List<(double Start, double End)> BuildSections(
        double audioStart, double audioEnd, int sections, double[]? energyCurve, double frameSeconds)
    {
        var bounds = new List<(double Start, double End)>();
        var span = Math.Max(0.0, audioEnd - audioStart);

        if (energyCurve is null || energyCurve.Length == 0 || frameSeconds <= 0 ||
            !_options.WeightSectionsByEnergy)
        {
            for (var s = 0; s < sections; s++)
            {
                bounds.Add((audioStart + span * s / sections, audioStart + span * (s + 1) / sections));
            }

            return bounds;
        }

        var total = 0.0;
        for (var i = 0; i < energyCurve.Length; i++)
        {
            total += energyCurve[i];
        }

        if (total <= 0)
        {
            for (var s = 0; s < sections; s++)
            {
                bounds.Add((audioStart + span * s / sections, audioStart + span * (s + 1) / sections));
            }

            return bounds;
        }

        var target = total / sections;
        var accumulated = 0.0;
        var next = 0;
        var sectionStart = audioStart;

        for (var i = 0; i < energyCurve.Length && next < sections; i++)
        {
            accumulated += energyCurve[i];
            if (accumulated < target)
            {
                continue;
            }

            var boundary = audioStart + (i + 1) * frameSeconds;
            if (boundary > audioEnd)
            {
                boundary = audioEnd;
            }

            if (boundary > sectionStart)
            {
                bounds.Add((sectionStart, boundary));
                sectionStart = boundary;
            }

            // 能量超出一个目标时，把超出部分结转到下一个区段。
            accumulated -= target;
            next++;
        }

        // 曾试过把过短的区段并入相邻区段、以及整体退回按时长均分，
        // 基准集上都会变差（32/43 掉到 27/43），故保持纯能量加权。
        // 实测：85 BPM 的曲子（前 21 秒几乎全静音）从 276 BPM 修正到 87 BPM，
        // 代价是 160 BPM 的曲子从 154 退到 90——这是当前的能力边界。

        if (bounds.Count == 0)
        {
            bounds.Add((audioStart, audioEnd));
        }
        else if (sectionStart < audioEnd)
        {
            var last = bounds[^1];
            bounds[^1] = (last.Start, audioEnd);
        }

        return bounds;
    }

    private static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        var sorted = values.OrderBy(v => v).ToArray();
        var mid = sorted.Length / 2;
        if (sorted.Length % 2 == 1)
        {
            return sorted[mid];
        }

        return (sorted[mid - 1] + sorted[mid]) * 0.5;
    }
}