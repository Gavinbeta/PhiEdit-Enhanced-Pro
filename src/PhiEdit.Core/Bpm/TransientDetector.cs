namespace PhiEdit.Core.Bpm;

/// <summary>
/// 专利 US 6,448,484 B1 的 System 2：在平滑声音能量曲线上找出瞬态位置。
///
/// 流程对应附图 FIG.1：
/// 块 110 建立初始检测比（正文为 30:1）；
/// 块 126 把初始窗口位置放在数据流末端；
/// 块 112 以 16 元素为窗口从末端向开头逐格扫描能量曲线；
/// 块 114 判断窗口内是否存在超过当前检测比的高度变化；
/// 块 116 命中时把窗口最高点加入瞬态数组；
/// 块 118/120 判断是否已到文件开头，否则窗口后退一格继续扫描；
/// 块 122 判断瞬态数量是否充足；
/// 块 124/126 数量不足时把检测比除以 1.2，并从末端重新扫描。
///
/// 块 114 的判据对应权利要求 4h「斜率超过预定值」与权利要求 5
/// 「识别被分析片段所在平均窗口内的平均能量，并据此确定预定值」：
/// 窗口内最高点与最低点之差（高度变化）必须超过「检测比 × 窗口平均能量」。
/// 用平均能量而不是谷值作基准，可以把缓慢的音量起伏与真正的起音区分开。
///
/// 扫描方向与专利一致：从数据流末端向开头回溯，因此瞬态数组天然是降序，
/// 最后再翻转为时间升序（对应权利要求 6j「按发生时间对瞬态排序」）。
/// </summary>
internal sealed class TransientDetector
{
    private readonly BpmAnalysisOptions _options;

    public TransientDetector(BpmAnalysisOptions options)
    {
        _options = options;
    }

    /// <summary>瞬态检测结果。</summary>
    public sealed class TransientResult
    {
        /// <summary>瞬态所在的帧下标（升序）。</summary>
        public required int[] Frames { get; init; }

        /// <summary>最终采用的检测比。</summary>
        public required double DetectionRatio { get; init; }

        /// <summary>每个瞬态的强度（窗口内的高度变化）。</summary>
        public required double[] Strengths { get; init; }
    }

    /// <summary>在平滑能量曲线上检测瞬态。</summary>
    public TransientResult Detect(double[] smoothEnergy, double frameSeconds)
    {
        return Detect(smoothEnergy, frameSeconds, _options.DetectionRatioFloor, -1);
    }

    /// <summary>在平滑能量曲线上检测瞬态，并指定检测比下限。</summary>
    public TransientResult Detect(double[] smoothEnergy, double frameSeconds, double ratioFloor)
    {
        return Detect(smoothEnergy, frameSeconds, ratioFloor, -1);
    }

    /// <summary>
    /// 在平滑能量曲线上检测瞬态。requiredCount 为负时按专利块 122 的原始口径
    /// （每小节 4 个瞬态、假定 82 BPM）计算「充足瞬态数」。
    /// </summary>
    public TransientResult Detect(double[] smoothEnergy, double frameSeconds, double ratioFloor, int requiredCount)
    {
        if (smoothEnergy.Length < 4)
        {
            return new TransientResult { Frames = Array.Empty<int>(), DetectionRatio = _options.InitialDetectionRatio, Strengths = Array.Empty<double>() };
        }

        var window = Math.Max(2, _options.TransientWindowSize);
        var globalMax = 0.0;
        for (var i = 0; i < smoothEnergy.Length; i++)
        {
            if (smoothEnergy[i] > globalMax)
            {
                globalMax = smoothEnergy[i];
            }
        }

        if (globalMax <= 0)
        {
            return new TransientResult { Frames = Array.Empty<int>(), DetectionRatio = _options.InitialDetectionRatio, Strengths = Array.Empty<double>() };
        }

        // 专利块 122：瞬态数量不足时按「每小节 4 个瞬态、假定 82 BPM」折算，
        // 这里用音频总时长换算成小节数。
        var durationSeconds = smoothEnergy.Length * frameSeconds;
        var measureSeconds = _options.BeatsPerMeasure * 60.0 / _options.ReferenceTempo;
        var required = requiredCount > 0
            ? requiredCount
            : (int)Math.Ceiling(_options.TransientsPerMeasure * durationSeconds / measureSeconds);

        var ratio = _options.InitialDetectionRatio;
        var frames = Array.Empty<int>();
        var strengths = Array.Empty<double>();
        var guard = 0;

        while (guard++ < 64)
        {
            frames = Scan(smoothEnergy, window, ratio, globalMax, out strengths);
            if (frames.Length >= required)
            {
                break;
            }

            // 块 124：检测比除以 1.2。
            ratio /= _options.DetectionRatioDivisor;
            if (ratio < ratioFloor)
            {
                // 检测比已降到下限，窗口内任何起伏都会被判为瞬态，
                // 此时结果已足够密集，直接采用本轮结果。
                break;
            }
        }

        return new TransientResult { Frames = frames, DetectionRatio = ratio, Strengths = strengths };
    }

    /// <summary>从末端向开头扫描一遍能量曲线，返回瞬态帧下标（升序）。</summary>
    private int[] Scan(double[] energy, int window, double ratio, double globalMax, out double[] strengths)
    {
        var found = new List<int>();
        var foundStrengths = new List<double>();
        var peakFloor = globalMax * _options.MinTransientPeakRatio;
        var suppression = Math.Max(1, _options.TransientMinSeparation);

        // 块 112/126：窗口从数据流末端开始，每次后退一格（块 120）。
        var end = energy.Length - 1;
        while (end >= window - 1)
        {
            var start = end - window + 1;

            // 窗口内的最高点、最低点与平均能量。
            var peak = double.NegativeInfinity;
            var trough = double.PositiveInfinity;
            var peakIndex = start;
            var sum = 0.0;
            for (var i = start; i <= end; i++)
            {
                var v = energy[i];
                if (v >= peak)
                {
                    // 取最后一个达到最大值的元素：平滑后的起音常是一段等值平台，
                    // 平台的首个元素并非局部极大，取最后一个才不会漏掉整个起音。
                    peak = v;
                    peakIndex = i;
                }

                if (v < trough)
                {
                    trough = v;
                }

                sum += v;
            }

            // 权利要求 4h/5：高度变化须超过按窗口平均能量确定的预定值。
            // 备选判据是专利正文的「峰谷比」：高度变化相对窗口谷值的倍数。
            // 前者在安静段落过于敏感，后者在响亮段落过于迟钝，实际用前者更稳。
            var average = sum / window;
            var heightChange = peak - trough;
            var passed = _options.TransientCriterion == TransientCriterion.PeakTrough
                ? heightChange > ratio * Math.Max(trough, peak * _options.TransientTroughFloorRatio)
                : heightChange > ratio * average;

            // 权利要求 4h：最高点须是曲线上的局部极大，缓慢起伏不算起音。
            var isLocalMax = peakIndex > 0 && peakIndex < energy.Length - 1 &&
                peak >= energy[peakIndex - 1] && peak > energy[peakIndex + 1];

            if (isLocalMax && peak >= peakFloor && passed)
            {
                // 块 116：把窗口最高点加入瞬态数组。
                // 同一次起音在平滑曲线上会形成一段隆起，靠得太近的命中会被抑制，
                // 否则间隔统计会被这些重复点打乱。
                var tooClose = found.Count > 0 && found[found.Count - 1] - peakIndex < suppression;
                if (!tooClose)
                {
                    found.Add(peakIndex);
                    foundStrengths.Add(heightChange);

                    // 跳过已命中的高点，避免相邻窗口重复记录同一处峰值。
                    end = peakIndex - 1;
                    continue;
                }
            }

            end--;
        }

        found.Reverse();
        foundStrengths.Reverse();
        strengths = foundStrengths.ToArray();
        return found.ToArray();
    }
}
