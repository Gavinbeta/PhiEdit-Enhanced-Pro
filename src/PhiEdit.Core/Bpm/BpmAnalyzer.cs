namespace PhiEdit.Core.Bpm;

/// <summary>
/// BPM 计算器入口：按专利 US 6,448,484 B1 的四个系统串联完成整条分析流程。
///
/// 1. System 1（块 100-108）把 PCM 变成平滑声音能量曲线；
/// 2. System 2（块 110-126）在曲线上找出瞬态位置；
/// 3. System 3（FIG.2 块 130-150）用速度测试遮罩在瞬态上搜索得到别名 BPM；
/// 4. System 4（FIG.3 块 160-174）用贝斯频带判定别名 BPM 是否需要翻倍；
/// 5. System 5（FIG.4 块 180-198）由最终 BPM 推导节拍位置数组。
/// </summary>
public static class BpmAnalyzer
{
    /// <summary>分析单声道 PCM，返回 BPM 与节拍位置。</summary>
    /// <param name="samples">单声道采样值，取值范围 -1~1。</param>
    /// <param name="sampleRate">采样率（Hz）。</param>
    /// <param name="options">分析参数，null 表示使用专利默认值。</param>
    public static BpmAnalysisResult Analyze(double[] samples, int sampleRate, BpmAnalysisOptions? options = null)
    {
        options ??= new BpmAnalysisOptions();
        options.Validate();
        ArgumentNullException.ThrowIfNull(samples);
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        var duration = (double)samples.Length / sampleRate;
        if (samples.Length == 0 || duration < options.MinDurationSeconds)
        {
            return new BpmAnalysisResult
            {
                Bpm = 0,
                AliasedBpm = 0,
                DurationSeconds = duration,
            };
        }

        var (audio, audioStart, audioEnd) = Prepare(samples, sampleRate, options);

        // System 1：块 100-108。
        var extractor = new SonicEnergyExtractor(options);
        var energy = extractor.Extract(audio, sampleRate);

        // System 2：块 110-126（全频带）。
        var detector = new TransientDetector(options);
        var transients = detector.Detect(energy.Smooth, energy.FrameSeconds);
        var transientTimes = ToTimes(transients.Frames, energy.FrameSeconds);

        // 没有足够的瞬态就没有速度可言（例如全静音输入）。
        if (transientTimes.Length < 4)
        {
            return new BpmAnalysisResult
            {
                Bpm = 0,
                AliasedBpm = 0,
                DurationSeconds = audioEnd - audioStart,
                DetectionRatio = transients.DetectionRatio,
                EnergyCurve = energy.Smooth,
                BassEnergyCurve = energy.SmoothBass,
                EnergyFrameSeconds = energy.FrameSeconds,
            };
        }

        // System 3：FIG.2 块 130-150。
        var search = new TempoMaskSearch(options);
        var searched = search.Search(transientTimes, energy.Smooth, audioStart, audioEnd, energy.FrameSeconds);

        // 第二遍扫描：专利块 122 只说「充足瞬态数」的判定标准留给实现者决定。
        // 第一遍用原文口径（每小节 4 个瞬态、假定 82 BPM），对快歌来说这个门槛
        // 远低于实际拍数，检测比会在瞬态还很稀疏时就停下，导致遮罩搜索与拍点网格
        // 都缺少数据。这里用第一遍得到的别名速度重新折算门槛，再扫一遍：
        // 门槛 = 时长 × 别名速度 / 60（每拍一个瞬态），瞬态密度因此贴近实际拍数。
        if (options.RefineTransientCount && searched.AliasedBpm > 0)
        {
            var span = audioEnd - audioStart;
            var required = (int)Math.Ceiling(span * searched.AliasedBpm / 60.0 * options.RefineTransientFactor);
            var refined = detector.Detect(energy.Smooth, energy.FrameSeconds, options.DetectionRatioFloor, required);
            if (refined.Frames.Length > transientTimes.Length)
            {
                transients = refined;
                transientTimes = ToTimes(refined.Frames, energy.FrameSeconds);
                searched = search.Search(transientTimes, energy.Smooth, audioStart, audioEnd, energy.FrameSeconds);
            }
        }

        // System 4：FIG.3 块 160-174。仅使用最低非直流频带重跑瞬态检测。
        var bassTransients = detector.Detect(energy.SmoothBass, energy.FrameSeconds, options.BassDetectionRatioFloor);
        var bassTimes = ToTimes(bassTransients.Frames, energy.FrameSeconds);
        var alias = new AliasResolver(options).Resolve(searched.AliasedBpm, bassTimes, bassTransients.Strengths);

        // 第二条独立路径：起音检测 + 自相关。只用于交叉校验，不参与最终 BPM。
        var crossDetector = new AutocorrelationTempoDetector(options);
        var crossTempo = crossDetector.Detect(energy.Smooth, energy.FrameSeconds);

        // System 5：FIG.4 块 180-198。
        var beats = new BeatMapBuilder(options).Build(alias.Bpm, transientTimes, energy.FrameSeconds);

        var assessment = BpmTrustEvaluator.Evaluate(
            new BpmAnalysisResult
            {
                Bpm = Math.Round(alias.Bpm, 2),
                AliasedBpm = Math.Round(alias.AliasedBpm, 2),
                CandidateMargin = searched.CandidateMargin,
                CrossTempoBpm = Math.Round(crossTempo, 2),
                BeatGrid = BuildQuarterGrid(alias.Bpm, transientTimes, transients.Strengths, audioStart, audioEnd),
                SectionTempos = searched.SectionTempos,
                TransientPositions = transientTimes,
                TransientStrengths = transients.Strengths,
            },
            crossTempo,
            options);

        return new BpmAnalysisResult
        {
            Bpm = Math.Round(alias.Bpm, 2),
            AliasedBpm = Math.Round(alias.AliasedBpm, 2),
            FoldUpApplied = alias.Folded,
            Confidence = Math.Clamp(searched.Margin, 0, 1),
            CandidateMargin = searched.CandidateMargin,
            EighthVariantBpm = searched.EighthVariantBpm,
            QuarterVariantBpm = searched.QuarterVariantBpm,
            CrossTempoBpm = Math.Round(crossTempo, 2),
            BeatPositions = beats,
            BeatGrid = BuildQuarterGrid(alias.Bpm, transientTimes, transients.Strengths, audioStart, audioEnd),
            HalfTimeBpm = Math.Round(alias.HalfTimeBpm, 2),
            HalfTimeBeatGrid = BuildQuarterGrid(alias.HalfTimeBpm, transientTimes, transients.Strengths, audioStart, audioEnd),
            TransientPositions = transientTimes,
            TransientStrengths = transients.Strengths,
            BassTransientPositions = bassTimes,
            BassTransientStrengths = bassTransients.Strengths,
            FoldUpRatio = alias.FoldUpRatio,
            ReferenceRatio = alias.ReferenceRatio,
            HalfRatio = alias.HalfRatio,
            SectionCount = options.SectionCount,
            SectionTempos = searched.SectionTempos,
            DurationSeconds = audioEnd - audioStart,
            DetectionRatio = transients.DetectionRatio,
            TransientCount = transientTimes.Length,
            EnergyCurve = energy.Smooth,
            BassEnergyCurve = energy.SmoothBass,
            EnergyFrameSeconds = energy.FrameSeconds,
            Assessment = assessment,
        };
    }

    /// <summary>把立体声混为单声道，并按需裁掉首尾静音。</summary>
    private static (double[] Audio, double Start, double End) Prepare(
        double[] samples, int sampleRate, BpmAnalysisOptions options)
    {
        var audio = samples;
        var start = 0.0;
        var end = (double)samples.Length / sampleRate;

        if (!options.TrimSilence)
        {
            return (audio, start, end);
        }

        var peak = 0.0;
        for (var i = 0; i < samples.Length; i++)
        {
            var v = Math.Abs(samples[i]);
            if (v > peak)
            {
                peak = v;
            }
        }

        if (peak <= 0)
        {
            return (audio, start, end);
        }

        var threshold = peak * options.SilenceThreshold;
        var first = 0;
        while (first < samples.Length && Math.Abs(samples[first]) < threshold)
        {
            first++;
        }

        var last = samples.Length - 1;
        while (last > first && Math.Abs(samples[last]) < threshold)
        {
            last--;
        }

        if (last <= first)
        {
            return (audio, start, end);
        }

        // 保留一点余量，避免裁掉刚好贴着首拍的起音。
        var margin = (int)(sampleRate * 0.05);
        first = Math.Max(0, first - margin);
        last = Math.Min(samples.Length - 1, last + margin);

        var trimmed = new double[last - first + 1];
        Array.Copy(samples, first, trimmed, 0, trimmed.Length);
        start = (double)first / sampleRate;
        end = (double)(last + 1) / sampleRate;

        return (trimmed, start, end);
    }

    private static double[] ToTimes(int[] frames, double frameSeconds)
    {
        var times = new double[frames.Length];
        for (var i = 0; i < frames.Length; i++)
        {
            times[i] = frames[i] * frameSeconds;
        }

        return times;
    }

    /// <summary>
    /// 由最终 BPM 推出四分音符拍点网格。
    ///
    /// 相位不能直接取第一个拍点：专利块 180-198 得到的拍点数组是八分音符粒度的，
    /// 它的第一个元素可能落在八分音符位置上，若直接拿来当四分音符网格的相位，
    /// 整条网格就会偏移半个拍，所有拍点都对不上起音。
    /// 因此这里按起音强度搜索相位：让总强度最大的那些起音落在网格线上，
    /// 再把网格向前回推到音频开头，保证连续覆盖全程。
    /// </summary>
    private static IReadOnlyList<double> BuildQuarterGrid(
        double bpm, double[] transientTimes, double[] strengths, double audioStart, double audioEnd)
    {
        if (bpm <= 0 || transientTimes.Length == 0)
        {
            return Array.Empty<double>();
        }

        var quarter = 60.0 / bpm;
        var tolerance = Math.Max(quarter * 0.08, 0.03);

        var bestPhase = 0.0;
        var bestScore = double.NegativeInfinity;
        var steps = 240;
        for (var step = 0; step < steps; step++)
        {
            var phase = quarter * step / steps;
            double score = 0;
            for (var i = 0; i < transientTimes.Length; i++)
            {
                var u = (transientTimes[i] - phase) / quarter;
                var distance = Math.Abs(u - Math.Round(u)) * quarter;
                if (distance <= tolerance)
                {
                    score += strengths.Length == transientTimes.Length ? strengths[i] : 1.0;
                }
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestPhase = phase;
            }
        }

        // 把相位回推到音频开头，让网格连续覆盖全程。
        var first = bestPhase - Math.Ceiling((bestPhase - audioStart) / quarter) * quarter;
        while (first > audioStart)
        {
            first -= quarter;
        }

        var grid = new List<double>();
        for (var t = first; t <= audioEnd + 1e-9; t += quarter)
        {
            grid.Add(t);
        }

        return grid;
    }
}
