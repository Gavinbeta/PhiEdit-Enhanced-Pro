using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PhiEdit.Core.Charts;

namespace PhiEdit.Core.IO;

/// <summary>
/// .pezp 项目格式：一个 ZIP 容器，保存可编辑的工程源文件。
/// 入口清单为 <c>info.json</c>，程序加载工程时先读取它。清单采用 JSON 字段，
/// 读取时按字段名取值，新增或删除其他字段都不影响读取（缺失字段用默认值）。
///
/// 目录结构：
///   info.json               工程清单（最重要，先读）
///   chart.json              谱面文件（RpeJson 格式）
///   audio/main.*            主音频
///   audio/other/*           其他音频（可选）
///   cover.*                 封面（可选）
///   skin/*                  材质包（可选）
/// </summary>
public static class ProjectStore
{
    public const string Extension = ".pezp";
    public const string ManifestName = "info.json";
    public const string ChartName = "chart.json";
    public const int ManifestVersion = 3;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>其他音频段落配置。</summary>
    public sealed class AudioTrack
    {
        /// <summary>包内资源名（如 audio/other/1.mp3）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>该段音频的偏移量（毫秒）。</summary>
        public double OffsetMilliseconds { get; set; }

        /// <summary>该段音频的音量分配（0~1，1 为原始音量）。</summary>
        public double Volume { get; set; } = 1;
    }

    /// <summary>
    /// 工程清单。字段稳定：读取按字段名，增删其他字段不影响；
    /// 旧文件缺少新字段时使用默认值。
    /// </summary>
    public sealed class Manifest
    {
        /// <summary>清单格式版本。</summary>
        public int Version { get; set; } = ManifestVersion;

        // ---- 原有谱面工程元数据（与 .pez 的 info.txt 字段对应） ----

        public string Name { get; set; } = "未命名";
        public string Artist { get; set; } = string.Empty;
        public string Charter { get; set; } = string.Empty;
        public string Difficulty { get; set; } = string.Empty;
        public string MainAudio { get; set; } = string.Empty;
        public string Cover { get; set; } = string.Empty;
        public double OffsetMilliseconds { get; set; }

        /// <summary>包内材质包资源名列表（原有内容）。</summary>
        public List<string> Skins { get; set; } = new();

        // ---- 材质包启用策略 ----

        /// <summary>
        /// 是否启用工程自带材质包。启用且 skin/* 下有合法材质包时加载它；
        /// 未启用时使用设置中的材质包；启用但无合法包时报错并回退设置中的材质包。
        /// </summary>
        public bool UseSkin { get; set; }

        // ---- 其他音频配置 ----

        /// <summary>是否启用其他音频。未启用时忽略 OtherAudio 的内容。</summary>
        public bool UseOtherAudio { get; set; }

        /// <summary>每段其他音频的资源名、偏移量与音量分配。</summary>
        public List<AudioTrack> OtherAudio { get; set; } = new();

        /// <summary>音符层元数据（全局分组）。为空时使用谱面默认层。</summary>
        public List<NoteLayer> NoteLayers { get; set; } = new();

        /// <summary>音乐层元数据（独立管理音乐指派与静音）。</summary>
        public List<MusicLayer> MusicLayers { get; set; } = new();

        // ---- 完整性校验 ----

        /// <summary>包内所有文件的 SHA-256 哈希（键为资源名，不含清单自身）。</summary>
        public Dictionary<string, string> Hashes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>打开后的项目：清单 + 谱面 JSON + 资源集合。</summary>
    public sealed class Project
    {
        public Manifest Manifest { get; set; } = new();
        public string ChartJson { get; set; } = string.Empty;
        public ChartAssetStore Assets { get; set; } = ChartAssetStore.Empty;
    }

    /// <summary>读取 .pezp 项目（先读 info.json 清单）。</summary>
    public static Project Open(string path) => Open(File.ReadAllBytes(path));

    /// <summary>读取 .pezp 项目字节。</summary>
    public static Project Open(byte[] bytes)
    {
        // 与 PEZ 导入共用文件数、总字节、单文件与压缩比限制，避免损坏包耗尽内存。
        var assets = ChartAssetStore.FromZip(bytes);
        var manifestName = assets.Names.FirstOrDefault(name =>
            Path.GetFileName(name).Equals(ManifestName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($".pezp 缺少入口清单 {ManifestName}。");
        var manifestBytes = assets.Resolve(manifestName)
            ?? throw new InvalidDataException($".pezp 的 {ManifestName} 无法读取。");

        Manifest manifest;
        try
        {
            var manifestText = Encoding.UTF8.GetString(manifestBytes).TrimStart('\uFEFF');
            using var manifestJson = JsonDocument.Parse(manifestText);
            manifest = JsonSerializer.Deserialize<Manifest>(manifestText, JsonOptions)
                ?? throw new InvalidDataException($".pezp 的 {ManifestName} 无法解析。");
            MigrateLegacyLayers(manifestJson.RootElement, manifest);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($".pezp 的 {ManifestName} 无法解析。", exception);
        }

        var chartName = assets.Names.FirstOrDefault(name =>
            name.Equals(ChartName, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(name).Equals(ChartName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($".pezp 缺少 {ChartName}。");
        var chartBytes = assets.Resolve(chartName)
            ?? throw new InvalidDataException($".pezp 的 {ChartName} 无法读取。");
        // 清单由 Project.Manifest 单独承载，不能再作为普通资源再次写入包内。
        assets.Remove(manifestName);

        return new Project
        {
            Manifest = manifest,
            ChartJson = Encoding.UTF8.GetString(chartBytes).TrimStart('\uFEFF'),
            Assets = assets,
        };
    }

    /// <summary>
    /// 1.19～1.20 的旧清单把音乐指派、静音和噪域标记放在 NoteLayers 中。
    /// 1.21 起这些数据拆到 MusicLayers / blockAreaList；这里在读取边界一次性迁移，
    /// 避免编辑器再按新模型保存时静默丢失旧工程配置。
    /// </summary>
    private static void MigrateLegacyLayers(JsonElement root, Manifest manifest)
    {
        if (TryGetPropertyInsensitive(root, "MusicLayers", out _))
        {
            return;
        }

        if (!TryGetPropertyInsensitive(root, "NoteLayers", out var layers) ||
            layers.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var noteLayers = new List<NoteLayer>();
        var musicLayers = new List<MusicLayer>();
        foreach (var layer in layers.EnumerateArray())
        {
            if (layer.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var isNoise = TryGetPropertyInsensitive(layer, "IsNoiseLayer", out var noise) &&
                noise.ValueKind == JsonValueKind.True;
            if (isNoise)
            {
                continue;
            }

            var noteLayer = new NoteLayer
            {
                Name = GetString(layer, "Name"),
                Visible = !TryGetPropertyInsensitive(layer, "Visible", out var visible) ||
                    visible.ValueKind is JsonValueKind.True,
            };
            noteLayers.Add(noteLayer);

            int? musicIndex = null;
            if (TryGetPropertyInsensitive(layer, "MusicIndex", out var index) &&
                index.ValueKind == JsonValueKind.Number && index.TryGetInt32(out var value) && value >= 0)
            {
                musicIndex = value;
            }

            musicLayers.Add(new MusicLayer
            {
                Name = noteLayer.Name,
                MusicIndex = noteLayers.Count == 1 ? null : musicIndex,
                MuteMusic = TryGetPropertyInsensitive(layer, "MuteMusic", out var muteMusic) &&
                    muteMusic.ValueKind == JsonValueKind.True,
                MuteHitSound = TryGetPropertyInsensitive(layer, "MuteHitSound", out var muteHit) &&
                    muteHit.ValueKind == JsonValueKind.True,
                Visible = noteLayer.Visible,
            });
        }

        if (noteLayers.Count == 0)
        {
            noteLayers.Add(new NoteLayer { Name = "默认", Visible = true });
        }

        if (musicLayers.Count == 0)
        {
            musicLayers.Add(new MusicLayer { Name = "主音乐", Visible = true });
        }

        manifest.NoteLayers = noteLayers;
        manifest.MusicLayers = musicLayers;
        manifest.Version = Math.Max(manifest.Version, ManifestVersion);
    }

    private static bool TryGetPropertyInsensitive(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string GetString(JsonElement element, string name) =>
        TryGetPropertyInsensitive(element, name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    /// <summary>保存 .pezp 项目：写入清单前先计算所有文件哈希。</summary>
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

    /// <summary>生成 .pezp 字节。</summary>
    public static byte[] ToBytes(Project project)
    {
        using var stream = new MemoryStream();
        WriteTo(stream, project);
        return stream.ToArray();
    }

    private static void WriteTo(Stream stream, Project project)
    {
        // 哈希覆盖 chart.json 与所有资源，清单自身不参与（自引用无意义）。
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ChartName] = ComputeHash(Encoding.UTF8.GetBytes(project.ChartJson)),
        };
        foreach (var name in project.Assets.Names)
        {
            var bytes = project.Assets.Resolve(name);
            if (bytes is not null)
            {
                hashes[name] = ComputeHash(bytes);
            }
        }
        project.Manifest.Hashes = hashes;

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

    /// <summary>计算 SHA-256 十六进制字符串。</summary>
    public static string ComputeHash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>
    /// 校验项目文件哈希：返回哈希不匹配或缺失的文件名列表。
    /// 清单中没有哈希记录的文件视为新增，不报错。
    /// </summary>
    public static IReadOnlyList<string> VerifyHashes(Project project)
    {
        var problems = new List<string>();
        foreach (var pair in project.Manifest.Hashes)
        {
            byte[]? bytes;
            if (pair.Key.Equals(ChartName, StringComparison.OrdinalIgnoreCase))
            {
                bytes = Encoding.UTF8.GetBytes(project.ChartJson);
            }
            else
            {
                bytes = project.Assets.Resolve(pair.Key);
            }
            if (bytes is null)
            {
                problems.Add(pair.Key);
                continue;
            }
            if (!string.Equals(ComputeHash(bytes), pair.Value, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add(pair.Key);
            }
        }
        return problems;
    }

    /// <summary>把 .pezp 转化为 .pez（info.txt + 谱面 + 音频 + 封面）。</summary>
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
    public static Project CreateFromChart(string chartJson, Manifest? manifest = null) => new()
    {
        Manifest = manifest ?? new Manifest(),
        ChartJson = chartJson,
    };

    /// <summary>用新的谱面 JSON 和元数据更新项目内容，保留已有资源。</summary>
    public static void Update(Project project, string chartJson, Manifest? manifest = null)
    {
        project.ChartJson = chartJson;
        if (manifest is not null)
        {
            project.Manifest = manifest;
        }
    }

    /// <summary>读取项目的谱面文档。</summary>
    public static string ReadChartJson(string projectPath) => Open(projectPath).ChartJson;

    /// <summary>读取项目的清单（info.json）。</summary>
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
