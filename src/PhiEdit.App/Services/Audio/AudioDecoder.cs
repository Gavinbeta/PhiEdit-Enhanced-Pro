using NAudio.Vorbis;
using NAudio.Wave;
using PureFlac;

namespace PhiEdit.App.Services.Audio;

/// <summary>把 mp3/wav/ogg/flac/m4a/aac/wma 一次性解码为统一 PCM，避免播放回调里读盘或解码。</summary>
public static class AudioDecoder
{
    private const int MaxMinutes = 20;

    public static PcmAudioBuffer Decode(byte[] bytes, string name)
    {
        // flac 不是 NAudio 的 WaveStream，走纯托管的 PureFlac 解码器单独处理。
        if (Path.GetExtension(name).Equals(".flac", StringComparison.OrdinalIgnoreCase))
        {
            return DecodeFlac(bytes, name);
        }

        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension is ".m4a" or ".mp4" or ".aac" or ".wma")
        {
            return DecodeMediaFoundation(bytes, name);
        }

        using var stream = new MemoryStream(bytes, writable: false);
        using WaveStream reader = Open(stream, name);

        var sourceRate = reader.WaveFormat.SampleRate;
        var channels = Math.Max(1, Math.Min(2, reader.WaveFormat.Channels));
        if (sourceRate <= 0 || reader.Length / Math.Max(1.0, reader.WaveFormat.AverageBytesPerSecond) > MaxMinutes * 60)
        {
            throw new InvalidDataException($"音频 {name} 超出可解码范围。");
        }

        var provider = reader.ToSampleProvider();
        var source = new List<float>((int)Math.Min(reader.Length / 4, 64L * 1024 * 1024));
        var chunk = new float[8192 * channels];
        int read;
        while ((read = provider.Read(chunk, 0, chunk.Length)) > 0)
        {
            for (var index = 0; index < read; index++)
            {
                source.Add(chunk[index]);
            }
        }

        return Resample(source, channels, sourceRate, name);
    }

    /// <summary>按扩展名选择解码器。</summary>
    /// <remarks>
    /// m4a / aac / wma 走 Media Foundation（Windows 自带解码器），
    /// 其余走 NAudio 自带的读取器。
    /// </remarks>
    private static WaveStream Open(Stream stream, string name)
    {
        var extension = Path.GetExtension(name).ToLowerInvariant();
        return extension switch
        {
            ".ogg" => new VorbisWaveReader(stream),
            ".wav" => new WaveFileReader(stream),
            _ => new Mp3FileReader(stream),
        };
    }

    /// <summary>
    /// 用 Windows 自带的 Media Foundation 解码 m4a / aac / wma。
    /// Media Foundation 的源读取器只接受文件路径，这里先落一个临时文件，
    /// 解码完成立即删除。
    /// </summary>
    private static PcmAudioBuffer DecodeMediaFoundation(byte[] bytes, string name)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phiedit-{Guid.NewGuid():N}{Path.GetExtension(name)}");
        try
        {
            File.WriteAllBytes(path, bytes);
            using var reader = new MediaFoundationReader(path);

            var sourceRate = reader.WaveFormat.SampleRate;
            var channels = Math.Max(1, Math.Min(2, reader.WaveFormat.Channels));
            if (sourceRate <= 0)
            {
                throw new InvalidDataException($"音频 {name} 无法解码，系统缺少对应的解码器。");
            }

            var provider = reader.ToSampleProvider();
            var source = new List<float>(1 << 20);
            var chunk = new float[8192 * channels];
            int read;
            while ((read = provider.Read(chunk, 0, chunk.Length)) > 0)
            {
                for (var index = 0; index < read; index++)
                {
                    source.Add(chunk[index]);
                }
            }

            return Resample(source, channels, sourceRate, name);
        }
        catch (Exception exception) when (exception is not InvalidDataException)
        {
            throw new InvalidDataException($"音频 {name} 无法解码：{exception.Message}");
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch
            {
                // 临时文件删除失败不影响结果。
            }
        }
    }

    /// <summary>用纯托管解码器读取 FLAC，输出交错小端 PCM。</summary>
    private static PcmAudioBuffer DecodeFlac(byte[] bytes, string name)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var decoder = new FlacStreamDecoder(stream, leaveOpen: true);

        var channels = Math.Max(1, Math.Min(2, decoder.Channels));
        var sourceRate = decoder.SampleRate;
        var bytesPerSample = Math.Clamp(decoder.BytesPerSample, 1, 4);
        if (sourceRate <= 0)
        {
            throw new InvalidDataException($"音频 {name} 采样率无效。");
        }

        var scale = 1f / (float)(1 << (bytesPerSample * 8 - 1));
        var source = new List<float>(1 << 20);
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = decoder.Read(buffer, 0, buffer.Length)) > 0)
        {
            var count = read / bytesPerSample;
            for (var i = 0; i < count; i++)
            {
                var value = 0;
                for (var b = 0; b < bytesPerSample; b++)
                {
                    value |= buffer[i * bytesPerSample + b] << (8 * b);
                }

                // 右对齐的有符号样本需要按位扩展符号位。
                if (bytesPerSample < 4)
                {
                    var shift = 32 - bytesPerSample * 8;
                    value = (value << shift) >> shift;
                }

                source.Add(value * scale);
            }
        }

        return Resample(source, channels, sourceRate, name);
    }

    /// <summary>把交错采样重采样到 44.1kHz 立体声。</summary>
    private static PcmAudioBuffer Resample(List<float> source, int channels, int sourceRate, string name)
    {
        if (source.Count == 0)
        {
            throw new InvalidDataException($"音频 {name} 没有采样数据。");
        }

        if (source.Count / (double)channels / sourceRate > MaxMinutes * 60)
        {
            throw new InvalidDataException($"音频 {name} 超出可解码范围。");
        }

        var targetFrames = (int)Math.Ceiling(source.Count / (double)channels * PcmAudioBuffer.SampleRate / sourceRate);
        var output = new float[targetFrames * 2];
        var lastFrame = source.Count / channels - 1;
        for (var frame = 0; frame < targetFrames; frame++)
        {
            var position = frame * (double)sourceRate / PcmAudioBuffer.SampleRate;
            var index = (int)Math.Floor(position);
            var fraction = (float)(position - index);
            var next = Math.Min(index + 1, lastFrame);
            for (var channel = 0; channel < 2; channel++)
            {
                var sourceChannel = channels == 1 ? 0 : channel;
                var left = source[Math.Min(index, lastFrame) * channels + sourceChannel];
                var right = source[next * channels + sourceChannel];
                output[frame * 2 + channel] = left + (right - left) * fraction;
            }
        }

        return new PcmAudioBuffer(output);
    }
}
