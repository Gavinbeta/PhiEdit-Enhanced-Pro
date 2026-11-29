using NAudio.Vorbis;
using NAudio.Wave;
using PhiEdit.Core.Charts;
using PhiEdit.Core.IO;

namespace PhiEdit.App.Services;

/// <summary>从谱面文件内的背景音乐读取时长（秒），不解码整首音频，只读流头部。</summary>
public static class ChartDurationHelper
{
    /// <summary>读取谱面内音乐的时长；失败返回 0。</summary>
    public static double ReadDuration(string chartPath)
    {
        try
        {
            ChartAssetStore assets;
            string text;
            var extension = Path.GetExtension(chartPath).ToLowerInvariant();
            if (extension == ProjectStore.Extension)
            {
                var project = ProjectStore.Open(chartPath);
                text = project.ChartJson;
                assets = project.Assets;
            }
            else if (extension is ".pez" or ".zip")
            {
                assets = ChartAssetStore.FromZip(File.ReadAllBytes(chartPath));
                var chartName = assets.FindChart();
                var bytes = chartName is null ? null : assets.Resolve(chartName);
                if (bytes is null)
                {
                    return 0;
                }
                text = System.Text.Encoding.UTF8.GetString(bytes);
            }
            else
            {
                text = File.ReadAllText(chartPath);
                assets = ChartAssetStore.FromDirectory(Path.GetDirectoryName(chartPath) ?? string.Empty);
            }

            var document = RpeJson.ReadWithWarnings(text).Chart;
            if (document.SongDuration > 0)
            {
                return document.SongDuration;
            }

            var songName = assets.FindSong(document.SongFilename);
            if (songName is null)
            {
                return 0;
            }
            var audio = assets.Resolve(songName);
            if (audio is null)
            {
                return 0;
            }

            return ReadAudioDuration(audio, songName);
        }
        catch
        {
            return 0;
        }
    }

    private static double ReadAudioDuration(byte[] bytes, string name)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using WaveStream reader = name.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)
            ? new VorbisWaveReader(stream)
            : name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
                ? new WaveFileReader(stream)
                : new Mp3FileReader(stream);
        return reader.TotalTime.TotalSeconds;
    }
}
