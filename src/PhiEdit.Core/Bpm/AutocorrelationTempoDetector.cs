namespace PhiEdit.Core.Bpm;

/// <summary>
/// 与速度遮罩搜索完全独立的第二条测速路径：起音检测 + 自相关。
///
/// 用途是交叉校验。两条路径不共享任何估计代码——遮罩搜索数的是
/// 「透过遮罩开口看得见几个瞬态」，这里数的是「能量曲线在某个周期上
/// 自身有多相似」。两者一致时结果可信，不一致时说明存在歧义。
///
/// 该路径不参与最终 BPM 的决定，只用于计算算法间差异。
/// </summary>
internal sealed class AutocorrelationTempoDetector
{
    private readonly BpmAnalysisOptions _options;

    public AutocorrelationTempoDetector(BpmAnalysisOptions options)
    {
        _options = options;
    }

    /// <summary>自相关测得的速度（0 表示没有得到可信结果）。</summary>
    public double Detect(double[] energyCurve, double frameSeconds)
    {
        if (energyCurve.Length < 32 || frameSeconds <= 0)
        {
            return 0;
        }

        // 减去均值：自相关关心的是形状，不是直流分量。
        var mean = 0.0;
        for (var i = 0; i < energyCurve.Length; i++)
        {
            mean += energyCurve[i];
        }

        mean /= energyCurve.Length;

        var centered = new double[energyCurve.Length];
        for (var i = 0; i < energyCurve.Length; i++)
        {
            centered[i] = energyCurve[i] - mean;
        }

        // 能量平方和（归一化用）。
        var energy = 0.0;
        for (var i = 0; i < centered.Length; i++)
        {
            energy += centered[i] * centered[i];
        }

        if (energy <= 0)
        {
            return 0;
        }

        // 自相关：R(lag) = Σ centered[t] · centered[t+lag]。
        // 拍点周期上会出现一组峰；真正的拍点周期是最小的那组非零峰。
        var correlations = new List<(double Lag, double Value)>();
        for (var lag = 1; lag < centered.Length / 2; lag++)
        {
            double sum = 0;
            for (var t = 0; t + lag < centered.Length; t++)
            {
                sum += centered[t] * centered[t + lag];
            }

            var value = sum / energy;
            if (value <= 0)
            {
                continue;
            }

            // 只保留局部极大。
            var previous = lag > 1 ? CorrelationAt(centered, energy, lag - 1) : 0;
            var next = CorrelationAt(centered, energy, lag + 1);
            if (value >= previous && value > next)
            {
                correlations.Add((lag, value));
            }
        }

        if (correlations.Count == 0)
        {
            return 0;
        }

        // 拍点周期应当在允许的速度范围内（允许半速/双速的换算空间）。
        var minLag = (int)Math.Floor(60.0 / (_options.MaxTempo * 2.0) / frameSeconds);
        var maxLag = (int)Math.Ceiling(60.0 / (_options.MinTempo / 2.0) / frameSeconds);
        if (maxLag >= centered.Length / 2)
        {
            maxLag = centered.Length / 2 - 1;
        }

        // 在候选峰里挑最显著的：先按相关强度排序，再按「周期是它的约数」归组，
        // 取每组里最慢（周期最长）的那个——那才是真正的拍点层级，
        // 更快的那些是它的细分。
        var best = correlations
            .Where(c => c.Lag >= minLag && c.Lag <= maxLag)
            .OrderByDescending(c => c.Value)
            .ToList();

        if (best.Count == 0)
        {
            return 0;
        }

        var strongest = best[0];
        var fundamental = strongest;

        // 若存在约为最强峰的整数分之一的显著峰，说明最强峰是细分，
        // 取更慢的那个作为拍点周期。
        foreach (var candidate in best)
        {
            if (candidate.Lag >= strongest.Lag)
            {
                continue;
            }

            var ratio = strongest.Lag / (double)candidate.Lag;
            var rounded = Math.Round(ratio);
            if (rounded < 2)
            {
                continue;
            }

            // 倍数关系，且慢的那个峰也不弱（至少达到最强峰的 40%）。
            if (Math.Abs(ratio - rounded) <= 0.1 && candidate.Value >= strongest.Value * 0.4)
            {
                fundamental = candidate;
                break;
            }
        }

        var seconds = fundamental.Lag * frameSeconds;
        return seconds > 0 ? 60.0 / seconds : 0;
    }

    /// <summary>指定滞后量的自相关值。</summary>
    private static double CorrelationAt(double[] centered, double energy, int lag)
    {
        if (lag <= 0 || lag >= centered.Length)
        {
            return 0;
        }

        double sum = 0;
        for (var t = 0; t + lag < centered.Length; t++)
        {
            sum += centered[t] * centered[t + lag];
        }

        return sum / energy;
    }
}
