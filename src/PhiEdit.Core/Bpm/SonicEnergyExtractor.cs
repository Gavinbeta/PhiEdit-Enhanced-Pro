namespace PhiEdit.Core.Bpm;

/// <summary>
/// 单个频带内「幅度与相位向量合成实数能量向量」的度量方式。
/// </summary>
public enum BandEnergyMode
{
    /// <summary>
    /// 相干求和：先把频带内各频点的复数系数相加再取模平方。
    /// 严格对应专利块 104「把幅度向量与相位向量合成为一条实数能量向量」，
    /// 因为相位参与了相加，能量会随频带内各分量是否同相而变化。
    /// </summary>
    Coherent,

    /// <summary>
    /// 功率求和：把频带内各频点的模平方相加，忽略相位。
    /// 对单个频带而言更稳定，动态范围更大，适合作为低频带（贝斯）曲线。
    /// </summary>
    Power,
}

/// <summary>频带自适应归一化的方式。</summary>
public enum BandNormalizationMode
{
    /// <summary>不归一化，直接使用原始频带能量。</summary>
    None,

    /// <summary>
    /// 用各频带原始能量的滑动均值归一化后再求差分。安静频带的起伏被压到
    /// 与响亮频带同一量级，起音在每个频带上都能显现出来，拍间则回到接近零。
    /// </summary>
    Energy,

    /// <summary>用各频带通量（半波整流差分）自身的滑动均值缩放通量。</summary>
    Flux,
}

/// <summary>
/// 专利 US 6,448,484 B1 的 System 1：把 PCM 时间序列变成「声音能量曲线」。
///
/// 流程对应专利附图：
/// 块 100 立体声混为单声道；
/// 块 102 对整段信号做 256 带傅里叶变换，得到频域的二维（幅度+相位）表示；
/// 块 104 把每个频带的幅度向量与相位向量合成为一条实数「能量向量」；
/// 块 106 把一个傅里叶窗内的各频带能量向量求和，得到粗糙声音能量曲线；
/// 块 108 做 9 元素宽的滑动平均，得到平滑声音能量曲线。
///
/// 块 104 的能量向量取频带内各频点复数系数之和的模平方，相位参与相加。
/// 块 106 之前先对每个频带做半波整流的一阶差分（参考实现的 diffrect 环节），
/// 使曲线在起音处隆起、拍间接近于零——这正是块 114 的高度变化比得以成立的前提。
/// </summary>
internal sealed class SonicEnergyExtractor
{
    private readonly BpmAnalysisOptions _options;
    private readonly Fft _fft;

    public SonicEnergyExtractor(BpmAnalysisOptions options)
    {
        _options = options;
        _fft = new Fft(options.FftSize);
    }

    /// <summary>频域分析产物。</summary>
    public sealed class EnergyResult
    {
        /// <summary>全频带能量曲线（块 106 + 108 的结果）。</summary>
        public required double[] Smooth { get; init; }

        /// <summary>最低非直流频带的能量曲线（FIG.3 块 160 需要的贝斯曲线）。</summary>
        public required double[] SmoothBass { get; init; }

        /// <summary>每帧对应的时长（秒）。</summary>
        public required double FrameSeconds { get; init; }
    }

    /// <summary>分析单声道信号。</summary>
    public EnergyResult Extract(double[] mono, int sampleRate)
    {
        var size = _options.FftSize;
        var hop = _options.HopSize;
        var bands = _options.BandCount;
        var bins = size / 2 + 1;

        // 频带划分：跳过直流分量，bin 1..size/2 均分到 256 个频带。
        // 附图 3 要求「只用最低的非直流频带」，因此 0 号频带即为最低频带。
        var bandStart = new int[bands + 1];
        var nonDcBins = bins - 1;
        for (var b = 0; b <= bands; b++)
        {
            bandStart[b] = 1 + (int)Math.Round((double)b * nonDcBins / bands);
        }

        // 附图 3 块 160：只用最低的非直流频带。频带边界按实际采样率换算成 bin 下标。
        var binWidth = (double)sampleRate / size;
        var bassFirst = Math.Max(1, (int)Math.Floor(_options.BassLowerFrequency / binWidth));
        var bassLast = Math.Min(bins - 1, (int)Math.Ceiling(_options.BassUpperFrequency / binWidth));
        if (bassLast < bassFirst)
        {
            bassLast = bassFirst;
        }

        var frames = Math.Max(0, (mono.Length - size) / hop + 1);
        var rough = new double[frames];
        var roughBass = new double[frames];

        var re = new double[size];
        var im = new double[size];
        var bandEnergy = new double[bands];
        var previousBandEnergy = new double[bands];
        var previousBassEnergy = 0.0;
        var bassFluxMean = 0.0;
        var bassMean = 0.0;

        // 逐频带自适应归一化用的滑动均值。
        var bandFluxMean = new double[bands];
        var bandMean = new double[bands];
        var bandMeanFrames = Math.Max(1, (int)Math.Round(_options.BandNormalizationSeconds / ((double)hop / sampleRate)));

        var window = new double[size];
        for (var i = 0; i < size; i++)
        {
            window[i] = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / (size - 1));
        }

        for (var f = 0; f < frames; f++)
        {
            var offset = f * hop;
            Array.Copy(mono, offset, re, 0, size);
            Array.Clear(im, 0, size);
            for (var i = 0; i < size; i++)
            {
                re[i] *= window[i];
            }

            _fft.Forward(re, im);

            // 块 104：把每个频带的幅度与相位合成为该频带的实数能量。
            for (var b = 0; b < bands; b++)
            {
                var sumRe = 0.0;
                var sumIm = 0.0;
                for (var k = bandStart[b]; k < bandStart[b + 1]; k++)
                {
                    sumRe += re[k];
                    sumIm += im[k];
                }

                bandEnergy[b] = sumRe * sumRe + sumIm * sumIm;

                if (_options.BandNormalization == BandNormalizationMode.Energy)
                {
                    // 用该频带原始能量的滑动均值归一化：安静频带的起伏被压到
                    // 与响亮频带同一量级，起音因此在每个频带上都能显现出来。
                    bandMean[b] += (bandEnergy[b] - bandMean[b]) / bandMeanFrames;
                    var floor = bandMean[b] * 1e-6 + 1e-12;
                    bandEnergy[b] /= bandMean[b] + floor;
                }
            }

            // 半波整流的一阶差分：只有能量上升才计入，起音处形成尖峰。
            var total = 0.0;
            for (var b = 0; b < bands; b++)
            {
                var rise = bandEnergy[b] - previousBandEnergy[b];
                if (rise < 0)
                {
                    rise = 0;
                }

                previousBandEnergy[b] = bandEnergy[b];

                if (_options.BandNormalization == BandNormalizationMode.Flux)
                {
                    // 按各频带通量自身的滑动均值缩放，让响度差异很大的频带
                    // 都能贡献出可比的起音强度。
                    bandFluxMean[b] += (rise - bandFluxMean[b]) / bandMeanFrames;
                    var floor = bandFluxMean[b] * 1e-6 + 1e-12;
                    rise /= bandFluxMean[b] + floor;
                }

                total += rise;
            }

            // 块 160：只用最低的非直流频带重算，取该频带自身的能量向量。
            var bassRise = 0.0;
            {
                var sumRe = 0.0;
                var sumIm = 0.0;
                var power = 0.0;
                for (var k = bassFirst; k <= bassLast; k++)
                {
                    sumRe += re[k];
                    sumIm += im[k];
                    power += re[k] * re[k] + im[k] * im[k];
                }

                var bassEnergy = _options.BassEnergyMode == BandEnergyMode.Power
                    ? power
                    : sumRe * sumRe + sumIm * sumIm;

                if (_options.BandNormalization == BandNormalizationMode.Energy)
                {
                    bassMean += (bassEnergy - bassMean) / bandMeanFrames;
                    var floor = bassMean * 1e-6 + 1e-12;
                    bassEnergy /= bassMean + floor;
                }

                bassRise = bassEnergy - previousBassEnergy;
                previousBassEnergy = bassEnergy;
                if (bassRise < 0)
                {
                    bassRise = 0;
                }

                if (_options.BandNormalization == BandNormalizationMode.Flux)
                {
                    bassFluxMean += (bassRise - bassFluxMean) / bandMeanFrames;
                    var floor = bassFluxMean * 1e-6 + 1e-12;
                    bassRise /= bassFluxMean + floor;
                }
            }

            // 块 106：把一个傅里叶窗内的各频带能量向量求和。
            rough[f] = total;
            roughBass[f] = bassRise;
        }

        return new EnergyResult
        {
            // 块 108：9 元素宽的滑动平均。
            Smooth = RunningAverage(rough, _options.EnergySmoothingWindow),
            SmoothBass = RunningAverage(roughBass, _options.EnergySmoothingWindow),
            FrameSeconds = (double)hop / sampleRate,
        };
    }

    /// <summary>居中的滑动平均，边缘按可用元素平均（专利块 108）。</summary>
    private static double[] RunningAverage(double[] data, int width)
    {
        if (width <= 1 || data.Length == 0)
        {
            return (double[])data.Clone();
        }

        var result = new double[data.Length];
        var half = width / 2;
        for (var i = 0; i < data.Length; i++)
        {
            var lo = Math.Max(0, i - half);
            var hi = Math.Min(data.Length - 1, i + half);
            var sum = 0.0;
            for (var j = lo; j <= hi; j++)
            {
                sum += data[j];
            }

            result[i] = sum / (hi - lo + 1);
        }

        return result;
    }
}
