namespace PhiEdit.Core.Bpm;

/// <summary>
/// 专利 US 6,448,484 B1 的 System 5（附图 FIG.4）：由最终 BPM 生成节拍位置数组。
///
/// 对应附图：
/// 块 180 按最终 BPM 建立测试遮罩：长 2 小节，开口按八分音符间隔排列，开口宽为八分音符时值的 10%；
/// 块 182 把遮罩的第一个开口对准一个有效的瞬态位置；
/// 块 184 判断超过 25% 的开口被瞬态填满；
/// 块 188 满足时把透过开口看到的瞬态记为有效，随后把遮罩推进到下一个位置；
/// 块 190 算出相邻有效瞬态之间的距离；
/// 块 192 判断该距离是否大于八分音符间隔的 1.5 倍；
/// 块 194 超过时在有效瞬态之间按八分音符间隔插值出最佳位置；
/// 块 196 把有效瞬态加入节拍位置数组。
/// </summary>
internal sealed class BeatMapBuilder
{
    private readonly BpmAnalysisOptions _options;

    public BeatMapBuilder(BpmAnalysisOptions options)
    {
        _options = options;
    }

    /// <summary>由瞬态序列与最终 BPM 推导节拍位置（秒）。</summary>
    public List<double> Build(double bpm, double[] transientTimes, double frameSeconds = 0)
    {
        var beats = new List<double>();
        if (bpm <= 0 || transientTimes.Length == 0)
        {
            return beats;
        }

        var eighth = 30.0 / bpm;

        // 开口宽为八分音符时值的 10%；但瞬态按帧定位，
        // 开口比帧还窄时框不住瞬态，故半宽至少取半个帧长。
        var halfWidth = Math.Max(eighth * _options.OpeningWidthRatio * 0.5, frameSeconds * 0.5);

        // 块 180：遮罩长 2 小节，即 8 个八分音符开口。
        var openingCount = _options.BeatMapMeasures * _options.BeatsPerMeasure * 2;

        var valid = new List<double>();

        // 块 182/184/188：对每个瞬态位置，把遮罩第一个开口对准它，
        // 检查是否有超过 25% 的开口被瞬态填满。
        for (var i = 0; i < transientTimes.Length; i++)
        {
            var anchor = transientTimes[i];
            var filled = 0;
            for (var k = 0; k < openingCount; k++)
            {
                var center = anchor + k * eighth;
                if (HasTransientNear(transientTimes, center, halfWidth))
                {
                    filled++;
                }
            }

            if (filled / (double)openingCount <= _options.BeatMapFillRatio)
            {
                continue;
            }

            // 块 188：把透过开口看到的瞬态记为有效。
            for (var k = 0; k < openingCount; k++)
            {
                var center = anchor + k * eighth;
                var index = FindTransientNear(transientTimes, center, halfWidth);
                if (index >= 0)
                {
                    valid.Add(transientTimes[index]);
                }
            }
        }

        valid.Sort();
        var unique = new List<double>();
        foreach (var time in valid)
        {
            if (unique.Count == 0 || time - unique[^1] > 1e-6)
            {
                unique.Add(time);
            }
        }

        // 块 190/192/194：相邻有效瞬态距离过大时，按八分音符间隔插值。
        var threshold = eighth * _options.BeatMapInterpolationFactor;
        var result = new List<double>();
        for (var i = 0; i < unique.Count; i++)
        {
            result.Add(unique[i]);
            if (i + 1 >= unique.Count)
            {
                break;
            }

            var gap = unique[i + 1] - unique[i];
            if (gap <= threshold)
            {
                continue;
            }

            var steps = (int)Math.Floor(gap / eighth);
            for (var s = 1; s < steps; s++)
            {
                result.Add(unique[i] + s * eighth);
            }
        }

        return result;
    }

    private static bool HasTransientNear(double[] transients, double center, double halfWidth) =>
        FindTransientNear(transients, center, halfWidth) >= 0;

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
}
