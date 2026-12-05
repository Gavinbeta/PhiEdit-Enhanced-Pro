using System.Text.Json;
using PhiEdit.Core.IO;

namespace PhiEdit.Core.Charts;

/// <summary>
/// 谱面库持久化服务。把谱面文件副本与索引存放在用户本地数据目录，
/// 记录导入过、创建过的谱面以及随程序分发的示例谱面。
/// </summary>
public sealed class ChartLibraryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _root;
    private readonly string _chartsDirectory;
    private readonly string _indexPath;
    private List<ChartLibraryItem> _items = new();

    public ChartLibraryStore(string? root = null)
    {
        _root = root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PhiEditEnhancedPro", "Library");
        _chartsDirectory = Path.Combine(_root, "Charts");
        _indexPath = Path.Combine(_root, "Index.json");
    }

    /// <summary>库根目录（供诊断/展示）。</summary>
    public string Root => _root;

    public IReadOnlyList<ChartLibraryItem> Items => _items;

    /// <summary>读取索引；文件不存在时创建空库。</summary>
    public void Load()
    {
        Directory.CreateDirectory(_chartsDirectory);

        // 程序尚未发布，不需要向前兼容：只保留 .pezp 工程。
        // 索引中的旧格式条目与其文件一并清理，.pezp 项目正常保留。
        if (File.Exists(_indexPath))
        {
            try
            {
                var json = File.ReadAllText(_indexPath);
                _items = JsonSerializer.Deserialize<List<ChartLibraryItem>>(json, JsonOptions) ?? new List<ChartLibraryItem>();
            }
            catch
            {
                _items = new List<ChartLibraryItem>();
            }
        }
        else
        {
            _items = new List<ChartLibraryItem>();
        }

        // 移除非 .pezp 的旧条目，并删除对应的旧格式文件。
        var stale = _items.Where(item =>
            string.IsNullOrWhiteSpace(item.FileName) ||
            !Path.GetExtension(item.FileName).Equals(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase) ||
            !TryGetStoredPath(item.FileName, out var path) ||
            !File.Exists(path)).ToList();
        foreach (var item in stale)
        {
            DeleteItemFiles(item);
            _items.Remove(item);
        }
        Save();
    }

    private void Save()
    {
        Directory.CreateDirectory(_chartsDirectory);
        var json = JsonSerializer.Serialize(_items, JsonOptions);
        File.WriteAllText(_indexPath, json);
    }

    /// <summary>
    /// 把示例谱面目录中的谱面登记入库（已登记过的跳过）。返回新增条目数。
    /// </summary>
    public int EnsureSeeded(string builtinDirectory)
    {
        if (!Directory.Exists(builtinDirectory))
        {
            return 0;
        }

        var added = 0;
        foreach (var path in Directory.EnumerateFiles(builtinDirectory)
                     .Where(path => Path.GetExtension(path).ToLowerInvariant() is ".pez" or ".zip" or ".json")
                     .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var key = Path.GetFileName(path);
            if (_items.Any(item => item.Source == ChartLibrarySource.Builtin &&
                                   string.Equals(item.SourceKey, key, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var storedName = StoreAsProject(path);
            var item = new ChartLibraryItem
            {
                FileName = storedName,
                SourceKey = key,
                Source = ChartLibrarySource.Builtin,
                AddedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
            };
            ReadMeta(path, item);
            if (string.IsNullOrWhiteSpace(item.Name) || item.Name == "未命名")
            {
                item.Name = Path.GetFileNameWithoutExtension(path);
            }

            _items.Add(item);
            added++;
        }

        if (added > 0)
        {
            Save();
        }
        return added;
    }

    /// <summary>
    /// 从任意路径导入谱面到库：.pez/.zip/.json 一律转化为 .pezp 工程存库，
    /// 程序后续所有操作都针对 .pezp。返回新条目。
    /// </summary>
    public ChartLibraryItem Import(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("谱面文件不存在", path);
        }

        var storedName = StoreAsProject(path);

        var item = new ChartLibraryItem
        {
            FileName = storedName,
            SourceKey = Path.GetFileName(path),
            Source = ChartLibrarySource.Imported,
            AddedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
        };
        ReadMeta(Path.Combine(_chartsDirectory, storedName), item);
        if (string.IsNullOrWhiteSpace(item.Name) || item.Name == "未命名")
        {
            item.Name = Path.GetFileNameWithoutExtension(path);
        }

        _items.Add(item);
        Save();
        return item;
    }

    /// <summary>新建谱面存入库：包装成 .pezp 工程并登记。</summary>
    public ChartLibraryItem Create(string chartJson, string? name = null)
    {
        var storedName = $"created-{Guid.NewGuid():N}{ProjectStore.Extension}";
        var path = Path.Combine(_chartsDirectory, storedName);
        var project = ProjectStore.CreateFromChart(chartJson, new ProjectStore.Manifest
        {
            Name = string.IsNullOrWhiteSpace(name) ? "未命名谱面" : name,
        });
        ProjectStore.Save(path, project);

        var item = new ChartLibraryItem
        {
            FileName = storedName,
            Source = ChartLibrarySource.Created,
            AddedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
            Name = string.IsNullOrWhiteSpace(name) ? "未命名谱面" : name,
        };
        _items.Add(item);
        Save();
        return item;
    }

    /// <summary>把完整项目（含音频/封面等资源）存入库并登记。</summary>
    public ChartLibraryItem CreateProject(ProjectStore.Project project, string? name = null)
    {
        var storedName = $"created-{Guid.NewGuid():N}{ProjectStore.Extension}";
        var path = Path.Combine(_chartsDirectory, storedName);
        if (string.IsNullOrWhiteSpace(name))
        {
            name = project.Manifest.Name;
        }
        if (!string.IsNullOrWhiteSpace(name))
        {
            project.Manifest.Name = name;
        }
        ProjectStore.Save(path, project);

        var item = new ChartLibraryItem
        {
            FileName = storedName,
            Source = ChartLibrarySource.Created,
            AddedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
            Name = string.IsNullOrWhiteSpace(name) ? "未命名谱面" : name,
        };
        ReadMeta(path, item);
        _items.Add(item);
        Save();
        return item;
    }

    /// <summary>更新谱面工程内容（保存时调用）：替换包内 chart.json，保留资源。</summary>
    public void UpdateContent(ChartLibraryItem item, string chartJson)
    {
        var path = GetPath(item);
        if (Path.GetExtension(path).Equals(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase))
        {
            var project = ProjectStore.Open(path);
            ProjectStore.Update(project, chartJson);
            ProjectStore.Save(path, project);
        }
        else
        {
            File.WriteAllText(path, chartJson);
        }
        Save();
    }

    /// <summary>清空谱面库：删除所有条目与库目录内的文件。</summary>
    public void ClearAll()
    {
        foreach (var item in _items.ToList())
        {
            DeleteItemFiles(item);
        }
        _items = new List<ChartLibraryItem>();
        // 清理未登记在索引中的孤儿文件（如残留背景图）。
        try
        {
            foreach (var file in Directory.EnumerateFiles(_chartsDirectory))
            {
                File.Delete(file);
            }
        }
        catch
        {
            // 单个文件删除失败不影响库清空。
        }
        Save();
    }

    public void Remove(string id)
    {
        var item = _items.FirstOrDefault(i => i.Id == id);
        if (item is null)
        {
            return;
        }
        _items.Remove(item);
        DeleteItemFiles(item);
        Save();
    }

    /// <summary>库内谱面文件的绝对路径。索引被篡改时拒绝越界路径。</summary>
    public string GetPath(ChartLibraryItem item) =>
        TryGetStoredPath(item.FileName, out var path)
            ? path
            : throw new InvalidDataException($"谱面库条目包含非法文件名：{item.FileName}");

    /// <summary>库内谱面背景图的绝对路径（无背景或路径非法时返回 null）。</summary>
    public string? GetBackgroundPath(ChartLibraryItem item) =>
        TryGetStoredPath(item.BackgroundFile, out var path) ? path : null;

    private bool TryGetStoredPath(string? fileName, out string path)
    {
        path = string.Empty;
        if (string.IsNullOrWhiteSpace(fileName) ||
            !string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal) ||
            fileName is "." or ".." || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return false;
        }

        var fullPath = Path.GetFullPath(Path.Combine(_chartsDirectory, fileName));
        var relative = Path.GetRelativePath(_chartsDirectory, fullPath);
        if (Path.IsPathRooted(relative) || relative is ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return false;
        }

        path = fullPath;
        return true;
    }

    private void DeleteItemFiles(ChartLibraryItem item)
    {
        TryDelete(GetPathIfSafe(item));
        if (!string.IsNullOrWhiteSpace(item.BackgroundFile))
        {
            TryDelete(GetBackgroundPath(item));
        }

        static void TryDelete(string? path)
        {
            if (path is null)
            {
                return;
            }

            try { File.Delete(path); }
            catch { /* 单个文件删除失败不影响索引清理。 */ }
        }
    }

    private string? GetPathIfSafe(ChartLibraryItem item) =>
        TryGetStoredPath(item.FileName, out var path) ? path : null;

    /// <summary>更新条目时长并持久化索引。</summary>
    public void SetDuration(ChartLibraryItem item, double seconds)
    {
        if (item.DurationSeconds == seconds)
        {
            return;
        }
        item.DurationSeconds = seconds;
        Save();
    }

    /// <summary>导出谱面到目标路径（当前仅支持单条，多选导出后续实现）。</summary>
    public void Export(ChartLibraryItem item, string targetPath)
    {
        File.Copy(GetPath(item), targetPath, overwrite: true);
    }

    /// <summary>把任意谱面文件转为 .pezp 工程存入库目录，返回库内文件名。</summary>
    private string StoreAsProject(string sourcePath)
    {
        var storedName = $"{Guid.NewGuid():N}{ProjectStore.Extension}";
        var target = Path.Combine(_chartsDirectory, storedName);
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (extension == ProjectStore.Extension)
        {
            File.Copy(sourcePath, target, overwrite: true);
        }
        else if (extension is ".pez" or ".zip")
        {
            ProjectStore.FromPez(sourcePath, target);
        }
        else
        {
            var project = ProjectStore.CreateFromChart(File.ReadAllText(sourcePath));
            ProjectStore.Save(target, project);
        }
        return storedName;
    }

    private void ReadMeta(string path, ChartLibraryItem item)
    {
        try
        {
            ChartAssetStore assets;
            string text;
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension == ProjectStore.Extension)
            {
                var project = ProjectStore.Open(path);
                text = project.ChartJson;
                assets = project.Assets;
                // 清单元数据优先。
                if (!string.IsNullOrWhiteSpace(project.Manifest.Name))
                {
                    item.Name = project.Manifest.Name;
                }
                if (!string.IsNullOrWhiteSpace(project.Manifest.Artist))
                {
                    item.Artist = project.Manifest.Artist;
                }
                if (!string.IsNullOrWhiteSpace(project.Manifest.Charter))
                {
                    item.Charter = project.Manifest.Charter;
                }
                if (!string.IsNullOrWhiteSpace(project.Manifest.Difficulty))
                {
                    item.Difficulty = project.Manifest.Difficulty;
                }
            }
            else if (extension is ".pez" or ".zip")
            {
                assets = ChartAssetStore.FromZip(File.ReadAllBytes(path));
                var chartName = assets.FindChart();
                var bytes = chartName is null ? null : assets.Resolve(chartName);
                if (bytes is null)
                {
                    return;
                }
                text = System.Text.Encoding.UTF8.GetString(bytes);
            }
            else
            {
                text = File.ReadAllText(path);
                assets = ChartAssetStore.FromDirectory(Path.GetDirectoryName(path) ?? string.Empty);
            }

            var chart = RpeJson.ReadWithWarnings(text).Chart;
            // 清单元数据已填充时不再覆盖（.pezp 的 project.json 是权威来源）。
            if (string.IsNullOrWhiteSpace(item.Name))
            {
                item.Name = string.IsNullOrWhiteSpace(chart.SongName) ? chart.ChartName : chart.SongName;
            }
            if (string.IsNullOrWhiteSpace(item.Artist))
            {
                item.Artist = chart.SongArtist;
            }
            if (string.IsNullOrWhiteSpace(item.Charter))
            {
                item.Charter = chart.ChartName;
            }
            if (string.IsNullOrWhiteSpace(item.Difficulty))
            {
                item.Difficulty = chart.Difficulty;
            }
            item.DurationSeconds = chart.SongDuration;

            // 提取谱面背景图作为卡片背景，随条目一起持久化。
            var backgroundName = assets.FindBackground(chart.Background);
            if (backgroundName is not null)
            {
                var image = assets.Resolve(backgroundName);
                if (image is not null)
                {
                    var imageExtension = Path.GetExtension(backgroundName);
                    if (string.IsNullOrWhiteSpace(imageExtension))
                    {
                        imageExtension = ".png";
                    }
                    var backgroundFile = $"bg-{item.Id}{imageExtension}";
                    File.WriteAllBytes(Path.Combine(_chartsDirectory, backgroundFile), image);
                    item.BackgroundFile = backgroundFile;
                }
            }

            var info = assets.ReadInfo();
            if (string.IsNullOrWhiteSpace(item.Name) && info.TryGetValue("Name", out var name))
            {
                item.Name = name;
            }
            if (string.IsNullOrWhiteSpace(item.Artist) && info.TryGetValue("Composer", out var composer))
            {
                item.Artist = composer;
            }
            if (string.IsNullOrWhiteSpace(item.Charter) && info.TryGetValue("Charter", out var charter))
            {
                item.Charter = charter;
            }
            if (string.IsNullOrWhiteSpace(item.Difficulty) && info.TryGetValue("Level", out var level))
            {
                item.Difficulty = level;
            }
        }
        catch
        {
            // 元数据解析失败不影响条目登记，显示文件名即可。
        }
    }
}
