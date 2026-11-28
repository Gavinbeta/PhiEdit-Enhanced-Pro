using NAudio.Vorbis;
using NAudio.Wave;
using PureFlac;

namespace PhiEdit.App.Services.Audio;

/// <summary>把 mp3/wav/ogg/flac/m4a/aac/wma 一次性解码为统一 PCM，避免播放回调里读盘或解码。</summary>
public static class AudioDecoder
{
    private const int MaxMinutes = 20;

    /// <summary>按文件内容（而非扩展名）判定的音频格式。</summary>
    private enum AudioFormat
    {
        Unknown,
        Mp3,
        Wav,
        Ogg,
        Flac,
        MediaFoundation,
    }

    public static PcmAudioBuffer Decode(byte[] bytes, string name)
    {
        var format = DetectFormat(bytes);

        return format switch
        {
            AudioFormat.Flac => DecodeFlac(bytes, name),
            AudioFormat.MediaFoundation => DecodeMediaFoundation(bytes, name),
            _ => DecodeWithNaudio(bytes, name, format),
        };
    }

    /// <summary>
    /// 按文件头的内容判定实际格式。
    ///
    /// 不能只看扩展名：实测音乐库里存在扩展名是 .flac 但内容其实是 MP3 的文件
    /// （带 1.3MB 的 ID3 封面标签，后面跟的是 MPEG 帧同步字节），
    /// 按扩展名走 FLAC 解码器会抛 "missing the 'fLaC' marker"。
    /// 反过来也有扩展名对但内容不符的情况，所以一律以内容为准。
    /// </summary>
    private static AudioFormat DetectFormat(byte[] bytes)
    {
        if (bytes.Length < 4)
        {
            return AudioFormat.Unknown;
        }

        // FLAC 允许在流前面带 ID3v2 标签，标记 'fLaC' 可能不在偏移 0。
        var flacStart = FindFlacStart(bytes);
        if (flacStart >= 0)
        {
            return AudioFormat.Flac;
        }

        // MP3 也可以带 ID3v2 标签，所以要在跳过标签后的位置找帧同步字节。
        var offset = SkipId3Tag(bytes);
        if (offset + 4 > bytes.Length)
        {
            return AudioFormat.Unknown;
        }

        var head = bytes[offset];

        // MPEG 帧同步：11 位全 1（0xFF），后跟 2 位层信息（0xE0~0xFF 区间）。
        if ((head & 0xE0) == 0xE0 && (bytes[offset + 1] & 0xF0) == 0xF0 &&
            (bytes[offset + 1] & 0x06) != 0x06)
        {
            return AudioFormat.Mp3;
        }

        if (head == (byte)'R' && bytes[offset + 1] == (byte)'I' &&
            bytes[offset + 2] == (byte)'F' && bytes[offset + 3] == (byte)'F')
        {
            return AudioFormat.Wav;
        }

        if (head == (byte)'O' && bytes[offset + 1] == (byte)'g' &&
            bytes[offset + 2] == (byte)'g' && bytes[offset + 3] == (byte)'S')
        {
            return AudioFormat.Ogg;
        }

        // ISO 基-media 文件（MP4 / M4A）：'ftyp' 标记。
        if (offset + 8 <= bytes.Length && bytes[offset + 4] == (byte)'f' && bytes[offset + 5] == (byte)'t' &&
            bytes[offset + 6] == (byte)'y' && bytes[offset + 7] == (byte)'p')
        {
            return AudioFormat.MediaFoundation;
        }

        // ASF 容器（WMA / WMV）：GUID 30 26 B2 75 8E 66 CF 11 A6 D9 00 AA 00 62 CE 6C。
        if (offset + 16 <= bytes.Length && bytes[offset] == 0x30 && bytes[offset + 1] == 0x26 &&
            bytes[offset + 2] == 0xB2 && bytes[offset + 3] == 0x75)
        {
            return AudioFormat.MediaFoundation;
        }

        // 没能识别出具体格式时，交给 NAudio 按扩展名兜底尝试。
        return AudioFormat.Unknown;
    }

    /// <summary>跳过文件头的 ID3v2 标签，返回音频数据起点。</summary>
    private static int SkipId3Tag(byte[] bytes)
    {
        if (bytes.Length < 10 || bytes[0] != (byte)'I' || bytes[1] != (byte)'D' || bytes[2] != (byte)'3')
        {
            return 0;
        }

        var tagSize = ((bytes[6] & 0x7F) << 21) | ((bytes[7] & 0x7F) << 14) |
            ((bytes[8] & 0x7F) << 7) | (bytes[9] & 0x7F);
        var offset = 10 + tagSize;

        // 标志位 0x10 表示标签尾部还有 10 字节的页脚。
        if ((bytes[5] & 0x10) != 0)
        {
            offset += 10;
        }

        return offset <= bytes.Length ? offset : 0;
    }

    /// <summary>
    /// 找出 FLAC 数据在字节流中的起点；不是 FLAC 时返回 -1。
    /// 正常文件起点就是 0；带 ID3v2 标签的文件需要跳过标签区。
    /// </summary>
    private static int FindFlacStart(byte[] bytes)
    {
        // 正常的 FLAC 以 'fLaC' 开头。
        if (bytes.Length >= 4 && bytes[0] == (byte)'f' && bytes[1] == (byte)'L' &&
            bytes[2] == (byte)'a' && bytes[3] == (byte)'C')
        {
            return 0;
        }

        // 带 ID3v2 标签：'ID3' + 版本(2) + 标志(1) + 同步安全长度(4)。
        if (bytes.Length >= 10 && bytes[0] == (byte)'I' && bytes[1] == (byte)'D' && bytes[2] == (byte)'3')
        {
            var tagSize = ((bytes[6] & 0x7F) << 21) | ((bytes[7] & 0x7F) << 14) |
                ((bytes[8] & 0x7F) << 7) | (bytes[9] & 0x7F);
            var offset = 10 + tagSize;

            // 标志位 0x10 表示标签尾部还有 10 字节的页脚。
            if ((bytes[5] & 0x10) != 0)
            {
                offset += 10;
            }

            if (offset + 4 <= bytes.Length && bytes[offset] == (byte)'f' && bytes[offset + 1] == (byte)'L' &&
                bytes[offset + 2] == (byte)'a' && bytes[offset + 3] == (byte)'C')
            {
                return offset;
            }
        }

        // 兜底：在前 1MB 内搜索 'fLaC' 标记。
        var limit = Math.Min(bytes.Length - 4, 1 << 20);
        for (var i = 0; i <= limit; i++)
        {
            if (bytes[i] == (byte)'f' && bytes[i + 1] == (byte)'L' &&
                bytes[i + 2] == (byte)'a' && bytes[i + 3] == (byte)'C')
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>用 NAudio 的读取器解码 mp3 / wav / ogg。</summary>
    private static PcmAudioBuffer DecodeWithNaudio(byte[] bytes, string name, AudioFormat format)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using WaveStream reader = Open(stream, name, format);
            return ReadWave(reader, name);
        }
        catch (InvalidOperationException) when (format == AudioFormat.Mp3)
        {
            // NAudio 的 Mp3FileReader 遇到中途改变采样率的 MP3 会抛异常
            //（"Got a frame at sample rate X, in an MP3 with sample rate Y"）。
            // 这类文件改用 Windows 自带的 Media Foundation 解码，它能处理变采样率。
            return DecodeMediaFoundation(bytes, name);
        }
    }

    /// <summary>把 NAudio 的读取器转成统一 PCM。</summary>
    private static PcmAudioBuffer ReadWave(WaveStream reader, string name)
    {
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

    /// <summary>按判定出的格式选择 NAudio 的读取器。</summary>
    private static WaveStream Open(Stream stream, string name, AudioFormat format)
    {
        if (format == AudioFormat.Ogg)
        {
            return new VorbisWaveReader(stream);
        }

        if (format == AudioFormat.Wav)
        {
            return new WaveFileReader(stream);
        }

        // 格式未识别时按扩展名兜底。
        var extension = Path.GetExtension(name).ToLowerInvariant();
        return extension switch
        {
            ".ogg" => new VorbisWaveReader(stream),
            ".wav" => new WaveFileReader(stream),
            _ => new Mp3FileReader(stream),
        };
    }

    /// <summary>
    /// 用 Windows 自带的 Media Foundation 解码 m4a / aac / wma / 变采样率 mp3。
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
        // 部分 FLAC 在流的开头带 ID3v2 标签，而 FLAC 的解码器要求从 'fLaC' 标记开始，
        // 直接喂给它会抛 "Not a FLAC stream (missing the 'fLaC' marker)"。
        // 这里先定位真正的 FLAC 数据起点，把标签区剥掉。
        var start = Math.Max(0, FindFlacStart(bytes));
        using var stream = new MemoryStream(bytes, start, bytes.Length - start, writable: false);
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
