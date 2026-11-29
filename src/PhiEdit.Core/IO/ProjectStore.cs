using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace PhiEdit.Core.IO;

/// <summary>
/// .pezp 项目格式：一个 ZIP 容器，保存可编辑的工程源文件，元数据字段与 .pez 的 info.txt 相似，
/// 因此可以随时无损转化为 .pez 谱面。
///
/// 目录结构：
///   project.json            项目清单（版本 + 元数据 + 文件索引）
///   chart.json              谱面文件（RpeJson 格式）
///   audio/main.*            主音频
///   audio/other/*           其他音频（可选）
///   cover.*                 封面（可选）
///   skin/*                  材质包（可选）
/// </summary>
public static class ProjectStore
{
    public const string Extension = ".pezp";
    public const string ManifestName = "project.json";
    public const string ChartName = "chart.json";
    public const int ManifestVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>项目清单：元数据与 .pez 的 info.txt 字段保持一致，另记录工程特有资源。</summary>
    public sealed class Manifest
    {
        public int Version { get; set; } = ManifestVersion;

        /// <summary>谱面名称（对应 info.txt 的 Name）。</summary>
        public string Name { get; set; } = "未命名";

        /// <summary>作曲（对应 info.txt 的 Composer）。</summary>
        public string Artist { get; set; } = string.Empty;

        /// <summary>谱师（对应 info.txt 的 Charter）。</summary>
        public string Charter { get; set; } = string.Empty;

        /// <summary>难度（对应 info.txt 的 Level）。</summary>
        public string Difficulty { get; set; } = string.Empty;

        /// <summary>主音频资源名（对应 info.txt 的 Song）。</summary>
        public string MainAudio { get; set; } = string.Empty;

        /// <summary>封面资源名（对应 info.txt 的 Picture）。</summary>
        public string Cover { get; set; } = string.Empty;

        /// <summary>背景音偏移（毫秒）。</summary>
        public double OffsetMilliseconds { get; set; }

        /// <summary>其他音频资源名列表（可选）。</summary>
        public List<string> OtherAudio { get; set; } = new();

        /// <summary>材质包资源名列表（可选）。</summary>
        public List<string> Skins { get; set; } = new();
    }

    /// <summary>打开后的项目：清单 + 谱面 JSON + 资源集合。</summary>
    public sealed class Project
    {
        public Manifest Manifest { get; set; } = new();
        public string ChartJson { get; set; } = string.Empty;
        public ChartAssetStore Assets { get; set; } = ChartAssetStore.Empty;
    }

    /// <summary>读取 .pezp 项目。</summary>
    public static Project Open(string path)
    {
        return Open(File.ReadAllBytes(path));
    }

    /// <summary>读取 .pezp 项目字节。</summary>
    public static Project Open(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entries = zip.Entries.Where(entry => !entry.FullName.EndsWith('/')).ToList();

        var manifestEntry = entries.FirstOrDefault(entry =>
            Path.GetFileName(entry.FullName).Equals(ManifestName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($".pezp 缺少 {ManifestName}。");

        Manifest manifest;
        using (var reader = new StreamReader(manifestEntry.Open(), Encoding.UTF8))
        {
            manifest = JsonSerializer.Deserialize<Manifest>(reader.ReadToEnd(), JsonOptions)
                ?? throw new InvalidDataException($".pezp 的 {ManifestName} 无法解析。");
        }

        var chartEntry = entries.FirstOrDefault(entry =>
            entry.FullName.Equals(ChartName, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(entry.FullName).Equals(ChartName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($".pezp 缺少 {ChartName}。");
        string chartJson;
        using (var reader = new StreamReader(chartEntry.Open(), Encoding.UTF8))
        {
            chartJson = reader.ReadToEnd();
        }

        var assets = new ChartAssetStore();
        foreach (var entry in entries)
        {
            if (entry.FullName.Equals(ManifestName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            using var buffer = new MemoryStream();
            using (var source = entry.Open())
            {
                source.CopyTo(buffer);
            }
            assets.Add(entry.FullName, buffer.ToArray());
        }

        return new Project { Manifest = manifest, ChartJson = chartJson, Assets = assets };
    }

    /// <summary>保存 .pezp 项目。同名资源以新内容覆盖。</summary>
    public static void Save(string path, Project project)
    {
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var temp = fullPath + ".tmp";
        using (var stream = File.Create(temp))
        {
            WriteTo(stream, project);
        }
        File.Move(temp, fullPath, overwrite: true);
    }

    /// <summary>生成 .pezp 字节（供保存/转化使用）。</summary>
    public static byte[] ToBytes(Project project)
    {
        using var stream = new MemoryStream();
        WriteTo(stream, project);
        return stream.ToArray();
    }

    private static void WriteTo(Stream stream, Project project)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);

        var manifestEntry = zip.CreateEntry(ManifestName, CompressionLevel.Optimal);
        using (var writer = new StreamWriter(manifestEntry.Open(), new UTF8Encoding(false)))
        {
            writer.Write(JsonSerializer.Serialize(project.Manifest, JsonOptions));
        }

        var chartEntry = zip.CreateEntry(ChartName, CompressionLevel.Optimal);
        using (var writer = new StreamWriter(chartEntry.Open(), new UTF8Encoding(false)))
        {
            writer.Write(project.ChartJson);
        }

        foreach (var name in project.Assets.Names)
        {
            var bytes = project.Assets.Resolve(name);
            if (bytes is null)
            {
                continue;
            }
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var target = entry.Open();
            target.Write(bytes, 0, bytes.Length);
        }
    }

    /// <summary>把 .pezp 转化为 .pez（info.txt + META + 谱面 + 音频 + 封面）。</summary>
    public static void ToPez(string projectPath, string pezPath)
    {
        var project = Open(projectPath);
        var bytes = ToPezBytes(project);
        var full = Path.GetFullPath(pezPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes);
    }

    /// <summary>生成 .pez 字节：元数据写成 info.txt，资源按原文件名放入包内。</summary>
    public static byte[] ToPezBytes(Project project)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var info = new StringBuilder();
            info.AppendLine($"Name: {project.Manifest.Name}");
            info.AppendLine($"Composer: {project.Manifest.Artist}");
            info.AppendLine($"Charter: {project.Manifest.Charter}");
            info.AppendLine($"Level: {project.Manifest.Difficulty}");
            info.AppendLine($"Song: {project.Manifest.MainAudio}");
            info.AppendLine($"Picture: {project.Manifest.Cover}");
            info.AppendLine($"Chart: {ChartName}");
            var infoEntry = zip.CreateEntry("info.txt", CompressionLevel.Optimal);
            using (var writer = new StreamWriter(infoEntry.Open(), new UTF8Encoding(false)))
            {
                writer.Write(info.ToString());
            }

            var chartEntry = zip.CreateEntry(ChartName, CompressionLevel.Optimal);
            using (var writer = new StreamWriter(chartEntry.Open(), new UTF8Encoding(false)))
            {
                writer.Write(project.ChartJson);
            }

            foreach (var name in project.Assets.Names)
            {
                var bytes = project.Assets.Resolve(name);
                if (bytes is null)
                {
                    continue;
                }
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var target = entry.Open();
                target.Write(bytes, 0, bytes.Length);
            }
        }
        return stream.ToArray();
    }

    /// <summary>把 .pez 谱面转化为 .pezp 工程（解析 info.txt 与包内资源）。</summary>
    public static void FromPez(string pezPath, string projectPath)
    {
        var bytes = File.ReadAllBytes(pezPath);
        var assets = ChartAssetStore.FromZip(bytes);
        var info = assets.ReadInfo();
        var manifest = new Manifest
        {
            Name = Get(info, "Name", "未命名"),
            Artist = Get(info, "Composer"),
            Charter = Get(info, "Charter"),
            Difficulty = Get(info, "Level"),
            MainAudio = assets.FindSong(Get(info, "Song")) ?? string.Empty,
            Cover = assets.FindBackground(Get(info, "Picture")) ?? string.Empty,
        };

        var chartName = assets.FindChart();
        var chartBytes = chartName is null ? null : assets.Resolve(chartName);
        var chartJson = chartBytes is null ? string.Empty : Encoding.UTF8.GetString(chartBytes);

        var project = new Project { Manifest = manifest, ChartJson = chartJson, Assets = assets };
        Save(projectPath, project);
    }

    /// <summary>从谱面 JSON 创建一个新项目（资源由调用方通过 project.Assets.Add 添加）。</summary>
    public static Project CreateFromChart(string chartJson, Manifest? manifest = null)
    {
        return new Project
        {
            Manifest = manifest ?? new Manifest(),
            ChartJson = chartJson,
        };
    }

    /// <summary>用新的谱面 JSON 和元数据更新项目内容，保留已有资源。</summary>
    public static void Update(Project project, string chartJson, Manifest? manifest = null)
    {
        project.ChartJson = chartJson;
        if (manifest is not null)
        {
            project.Manifest = manifest;
        }
    }

    /// <summary>读取项目的谱面文档（供谱面库元数据提取使用）。</summary>
    public static string ReadChartJson(string projectPath) => Open(projectPath).ChartJson;

    /// <summary>读取项目的清单（供谱面库元数据提取使用）。</summary>
    public static Manifest ReadManifest(string projectPath) => Open(projectPath).Manifest;

    private static string Get(IReadOnlyDictionary<string, string> info, string key, string fallback = "")
    {
        if (info.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
        {
            return value;
        }
        return fallback;
    }
}
