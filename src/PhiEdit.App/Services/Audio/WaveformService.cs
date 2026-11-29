namespace PhiEdit.App.Services.Audio;

/// <summary>从 PCM 计算波形包络：把整段音频降采样成固定数量的 (min, max) 对数对。</summary>
public static class WaveformService
{
    /// <summary>默认包络分辨率（时间片数量）。</summary>
    public const int DefaultBuckets = 400;

    /// <summary>
    /// 按时间片计算振幅范围并归一化到 -1..1。
    /// 返回成对数据 [min0, max0, min1, max1, ...]，每个时间片一对。
    /// </summary>
    public static float[] BuildEnvelope(PcmAudioBuffer buffer, int buckets = DefaultBuckets)
    {
        var frames = buffer.Frames;
        var samples = buffer.Samples;
        if (frames <= 0 || samples.Length == 0)
        {
            return Array.Empty<float>();
        }

        buckets = Math.Max(1, buckets);
        var result = new float[buckets * 2];
        var mins = new float[buckets];
        var maxs = new float[buckets];
        var counts = new int[buckets];
        var peak = 0f;

        for (var frame = 0; frame < frames; frame++)
        {
            // 用 double 计算比例，避免 frame * buckets 在大音频上整数溢出。
            var bucket = Math.Min(buckets - 1, (int)((double)frame / frames * buckets));
            // 立体声取左右声道平均作为该帧振幅。
            var left = samples[frame * 2];
            var right = samples[frame * 2 + 1];
            var value = (left + right) * 0.5f;
            if (value < mins[bucket])
            {
                mins[bucket] = value;
            }
            if (value > maxs[bucket])
            {
                maxs[bucket] = value;
            }
            counts[bucket]++;
            var magnitude = Math.Abs(value);
            if (magnitude > peak)
            {
                peak = magnitude;
            }
        }

        var scale = peak > 0 ? 1f / peak : 1f;
        for (var i = 0; i < buckets; i++)
        {
            if (counts[i] == 0)
            {
                continue;
            }
            result[i * 2] = mins[i] * scale;
            result[i * 2 + 1] = maxs[i] * scale;
        }
        return result;
    }
}
