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
    }

    /// <summary>在瞬态序列上搜索速度。</summary>
    public SearchResult Search(double[] transientTimes, double audioStart, double audioEnd)
    {
        var sectionTempos = new List<double>();
        var margins = new List<double>();

        var sections = Math.Max(1, _options.SectionCount);
        var span = Math.Max(0.0, audioEnd - audioStart);

        for (var s = 0; s < sections; s++)
        {
            // 块 134：把遮罩覆盖到文件的某个区段上。区段在可用音频上均匀分布。
            var sectionStart = audioStart + span * s / sections;
            var sectionEnd = audioStart + span * (s + 1) / sections;

            foreach (var note in new[] { NoteUnit.Eighth, NoteUnit.Quarter })
            {
                var (tempo, sectionMargin) = BestTempoFor(transientTimes, sectionStart, sectionEnd, note);
                sectionTempos.Add(tempo);
                margins.Add(sectionMargin);
            }
        }

        var aliased = Median(sectionTempos);
        var averageMargin = margins.Count > 0 ? margins.Average() : 0.0;

        return new SearchResult
        {
            AliasedBpm = aliased,
            SectionTempos = sectionTempos,
            Margin = averageMargin,
        };
    }

    private enum NoteUnit
    {
        /// <summary>八分音符步长（FIG.2 块 132）。</summary>
        Eighth,

        /// <summary>四分音符步长（FIG.2 块 148）。</summary>
        Quarter,
    }

    /// <summary>对一个区段跑完整的 FIG.2 流程，返回最佳候选速度。</summary>
    private (double Tempo, double Margin) BestTempoFor(
        double[] transientTimes, double sectionStart, double sectionEnd, NoteUnit note)
    {
        var best = _options.MinTempo;
        var bestCount = -1;
        var secondCount = -1;
        var bestTempos = new List<double>();

        for (var tempo = _options.MinTempo; tempo <= _options.MaxTempo + 1e-9; tempo += _options.TempoStep)
        {
            var count = CountVisible(transientTimes, sectionStart, sectionEnd, tempo, note);
            if (count > bestCount)
            {
                secondCount = bestCount;
                bestCount = count;
                best = tempo;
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

        return (Math.Round(best, 1), margin);
    }

    /// <summary>
    /// 块 132/136/138：建立遮罩、滑动 40 次，取透过遮罩可见瞬态数量的最大值。
    /// </summary>
    private int CountVisible(
        double[] transientTimes, double sectionStart, double sectionEnd, double tempo, NoteUnit note)
    {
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

        // 块 132：开口宽为间隔的 10%。
        var halfWidth = spacing * _options.OpeningWidthRatio * 0.5;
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
        for (var k = 0; k < steps; k++)
        {
            if (hits[k] > best)
            {
                best = hits[k];
            }
        }

        return best;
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
