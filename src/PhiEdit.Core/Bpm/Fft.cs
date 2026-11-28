namespace PhiEdit.Core.Bpm;

/// <summary>
/// 基 2 迭代式 FFT（Cooley–Tukey）。用于专利 System 1 的多频带频域分析。
/// 约定：X[k] = Σ x[n]·e^(-2πikn/N)。
/// </summary>
internal sealed class Fft
{
    private readonly int _n;
    private readonly int[] _reversed;
    private readonly double[][] _cos;
    private readonly double[][] _sin;

    public Fft(int n)
    {
        if (n <= 0 || (n & (n - 1)) != 0)
        {
            throw new ArgumentException("FFT 长度必须是 2 的幂。", nameof(n));
        }

        _n = n;
        var bits = 0;
        while ((1 << bits) < n)
        {
            bits++;
        }

        _reversed = new int[n];
        for (var i = 0; i < n; i++)
        {
            var r = 0;
            for (var b = 0; b < bits; b++)
            {
                r = (r << 1) | ((i >> b) & 1);
            }

            _reversed[i] = r;
        }

        // 每一级蝶形运算各用一组旋转因子，避免重复三角函数计算。
        _cos = new double[bits + 1][];
        _sin = new double[bits + 1][];
        for (var stage = 0; stage <= bits; stage++)
        {
            var len = 1 << stage;
            var half = len >> 1;
            var c = new double[half];
            var s = new double[half];
            for (var i = 0; i < half; i++)
            {
                var angle = -2.0 * Math.PI * i / len;
                c[i] = Math.Cos(angle);
                s[i] = Math.Sin(angle);
            }

            _cos[stage] = c;
            _sin[stage] = s;
        }
    }

    /// <summary>长度。</summary>
    public int Length => _n;

    /// <summary>原地正向变换。</summary>
    public void Forward(double[] re, double[] im)
    {
        for (var i = 0; i < _n; i++)
        {
            var j = _reversed[i];
            if (j > i)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int len = 2, stage = 1; len <= _n; len <<= 1, stage++)
        {
            var half = len >> 1;
            var cos = _cos[stage];
            var sin = _sin[stage];
            for (var i = 0; i < _n; i += len)
            {
                for (var j = 0; j < half; j++)
                {
                    var a = i + j;
                    var b = a + half;
                    var vr = re[b] * cos[j] - im[b] * sin[j];
                    var vi = re[b] * sin[j] + im[b] * cos[j];
                    re[b] = re[a] - vr;
                    im[b] = im[a] - vi;
                    re[a] += vr;
                    im[a] += vi;
                }
            }
        }
    }
}
