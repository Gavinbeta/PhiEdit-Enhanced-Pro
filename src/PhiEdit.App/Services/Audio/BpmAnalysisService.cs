using PhiEdit.Core.Bpm;
using PhiEdit.Core.IO;

namespace PhiEdit.App.Services.Audio;

/// <summary>
/// BPM 计算服务：把音频或谱面包解出 PCM，交给 <see cref="BpmAnalyzer"/> 分析。
/// 分析是纯计算且耗时较长，统一放到后台线程执行。
/// </summary>
public sealed class BpmAnalysisService
{
    /// <summary>可以送入分析的音频扩展名。</summary>
    public static readonly string[] AudioExtensions =
        { ".mp3", ".wav", ".ogg", ".flac", ".m4a", ".mp4", ".aac", ".wma" };

    /// <summary>可以从中提取音频的谱面包扩展名。</summary>
    public static readonly string[] PackageExtensions = { ".pezp", ".pez", ".zip" };

    /// <summary>分析一个文件：既支持直接音频，也支持内含音频的谱面包。</summary>
    public async Task<BpmAnalysisResult> AnalyzeAsync(string path, CancellationToken cancellationToken = default)
    {
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return await Task.Run(() => AnalyzeBytes(bytes, path), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>把字节内容解码为 PCM：谱面包取包内音乐，纯音频直接解码。</summary>
    public static PcmAudioBuffer Decode(byte[] bytes, string name)
    {
        var extension = Path.GetExtension(name);
        if (extension.Equals(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase))
        {
            var project = ProjectStore.Open(bytes);
            var song = string.IsNullOrWhiteSpace(project.Manifest.MainAudio)
                ? project.Assets.FindSong(null)
                : project.Manifest.MainAudio;
            if (song is null)
            {
                throw new InvalidDataException($"项目 {name} 内没有找到主音频。");
            }
            var audio = project.Assets.Resolve(song)
                ?? throw new InvalidDataException($"项目 {name} 内的主音频读取失败。");
            return AudioDecoder.Decode(audio, song);
        }
        if (PackageExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            var store = ChartAssetStore.FromZip(bytes);
            var song = store.FindSong(null);
            if (song is null)
            {
                throw new InvalidDataException($"谱面包 {name} 内没有找到音频文件。");
            }

            var audio = store.Resolve(song);
            if (audio is null)
            {
                throw new InvalidDataException($"谱面包 {name} 内的音频读取失败。");
            }

            return AudioDecoder.Decode(audio, song);
        }

        return AudioDecoder.Decode(bytes, name);
    }

    /// <summary>分析一段已解码的 PCM。</summary>
    public static BpmAnalysisResult Analyze(PcmAudioBuffer buffer)
    {
        var frames = buffer.Frames;
        var mono = new double[frames];
        for (var i = 0; i < frames; i++)
        {
            mono[i] = (buffer.Samples[i * 2] + buffer.Samples[i * 2 + 1]) * 0.5;
        }

        return BpmAnalyzer.Analyze(mono, PcmAudioBuffer.SampleRate, new BpmAnalysisOptions());
    }

    /// <summary>分析一段字节内容：按扩展名判断是纯音频还是谱面包。</summary>
    public static BpmAnalysisResult AnalyzeBytes(byte[] bytes, string name)
    {
        return Analyze(Decode(bytes, name));
    }
}
