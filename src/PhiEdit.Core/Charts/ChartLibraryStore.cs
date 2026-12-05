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

    private string _root;
    private string _chartsDirectory;
    private string _indexPath;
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

    /// <summary>可见条目（软删除项不显示）。</summary>
    public IReadOnlyList<ChartLibraryItem> Items => _items.Where(item => !item.IsSoftDeleted).ToList();

    /// <summary>全部条目（含软删除）。</summary>
    public IReadOnlyList<ChartLibraryItem> AllItems => _items;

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

        // 仅链接项没有库内文件，不参与文件清理；其源文件失效由"清理失效链接"处理。
        // 其余非 .pezp 的旧条目与文件一并清理。
        var stale = _items.Where(item =>
            item.LinkMode == ChartLinkMode.LinkOnly
                ? false
                : string.IsNullOrWhiteSpace(item.FileName) ||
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
    /// 导入谱面。.pezp 按 mode 决定仅链接/复制并链接/复制不链接；
    /// .pez/.zip/.json/.pec 一律转为 .pezp 直接存库、不链接。
    /// mode 为空时按"复制但不链接"处理。
    /// </summary>
    public ChartLibraryItem Import(string path, string? mode = null)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("谱面文件不存在", path);
        }

        var fullPath = Path.GetFullPath(path);
        var isProject = Path.GetExtension(fullPath).Equals(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase);
        var linkMode = isProject ? ParseLinkMode(mode) : ChartLinkMode.None;

        var item = new ChartLibraryItem
        {
            SourceKey = Path.GetFileName(fullPath),
            Source = ChartLibrarySource.Imported,
            AddedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
            LinkMode = linkMode,
        };

        if (linkMode == ChartLinkMode.LinkOnly)
        {
            // 仅链接：库内不保存工程文件，只记录源绝对路径。
            item.LinkedPath = fullPath;
            ReadMeta(fullPath, item);
        }
        else
        {
            item.FileName = StoreAsProject(fullPath);
            if (linkMode == ChartLinkMode.CopyAndLink)
            {
                item.LinkedPath = fullPath;
            }
            ReadMeta(Path.Combine(_chartsDirectory, item.FileName), item);
        }

        if (string.IsNullOrWhiteSpace(item.Name) || item.Name == "未命名")
        {
            item.Name = Path.GetFileNameWithoutExtension(fullPath);
        }

        _items.Add(item);
        Save();
        return item;
    }

    /// <summary>把设置里的模式文本解析为枚举。</summary>
    public static ChartLinkMode ParseLinkMode(string? mode) => mode switch
    {
        "仅链接到该谱面" => ChartLinkMode.LinkOnly,
        "复制一份到谱面库存储并链接" => ChartLinkMode.CopyAndLink,
        "复制一份但不链接" => ChartLinkMode.None,
        _ => ChartLinkMode.None,
    };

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

    /// <summary>软删除：不显示条目，但文件与配置保留。</summary>
    public void SoftDelete(string id)
    {
        var item = _items.FirstOrDefault(i => i.Id == id);
        if (item is null)
        {
            return;
        }
        item.IsSoftDeleted = true;
        Save();
    }

    /// <summary>删除条目但保留文件（用于回收站删除成功后清理索引）。</summary>
    public void RemoveEntryOnly(string id)
    {
        var item = _items.FirstOrDefault(i => i.Id == id);
        if (item is null)
        {
            return;
        }
        _items.Remove(item);
        Save();
    }

    /// <summary>取得待删条目的库内文件路径（仅链接项返回 null）。</summary>
    public string? GetLibraryFilePath(ChartLibraryItem item) =>
        item.LinkMode == ChartLinkMode.LinkOnly ? null : GetPathIfSafe(item);

    /// <summary>
    /// 谱面文件的绝对路径：仅链接项返回源路径，其余返回库内路径（索引被篡改时拒绝越界）。
    /// </summary>
    public string GetPath(ChartLibraryItem item) =>
        item.LinkMode == ChartLinkMode.LinkOnly
            ? GetLinkedPath(item)
            : TryGetStoredPath(item.FileName, out var path)
                ? path
                : throw new InvalidDataException($"谱面库条目包含非法文件名：{item.FileName}");

    /// <summary>仅链接项的源绝对路径；路径为空或文件不存在时抛异常。</summary>
    public string GetLinkedPath(ChartLibraryItem item)
    {
        if (string.IsNullOrWhiteSpace(item.LinkedPath) || !File.Exists(item.LinkedPath))
        {
            throw new InvalidDataException($"谱面链接失效：{item.LinkedPath}");
        }
        return item.LinkedPath;
    }

    /// <summary>临时目录：程序安装目录下的 Temp 子目录。</summary>
    public static string TempDirectory => Path.Combine(AppContext.BaseDirectory, "Temp");

    /// <summary>
    /// 为仅链接项创建临时工作副本。返回临时文件路径。
    /// 编辑器修改临时文件，保存后由 CommitTempAndDelete 覆盖回源文件并删除临时文件。
    /// </summary>
    public string CreateTempCopy(ChartLibraryItem item)
    {
        if (item.LinkMode != ChartLinkMode.LinkOnly)
        {
            throw new InvalidOperationException("仅链接模式才需要临时工作副本。");
        }
        var source = GetLinkedPath(item);
        Directory.CreateDirectory(TempDirectory);
        var tempPath = Path.Combine(TempDirectory, $"{item.Id}{ProjectStore.Extension}");
        File.Copy(source, tempPath, overwrite: true);
        return tempPath;
    }

    /// <summary>把临时文件覆盖回链接源并删除临时文件。返回是否成功。</summary>
    public bool CommitTempAndDelete(ChartLibraryItem item, string tempPath)
    {
        if (item.LinkMode != ChartLinkMode.LinkOnly ||
            string.IsNullOrWhiteSpace(item.LinkedPath) ||
            !File.Exists(tempPath))
        {
            return false;
        }
        File.Copy(tempPath, item.LinkedPath, overwrite: true);
        TryDeleteFile(tempPath);
        return true;
    }

    private static void TryDeleteFile(string path)
    {
        try { File.Delete(path); } catch { /* 临时文件删除失败不影响保存结果。 */ }
    }

    /// <summary>条目是否有链接（仅链接或复制并链接）。</summary>
    public static bool HasLink(ChartLibraryItem item) =>
        item.LinkMode is ChartLinkMode.LinkOnly or ChartLinkMode.CopyAndLink &&
        !string.IsNullOrWhiteSpace(item.LinkedPath);

    /// <summary>库内谱面背景图的绝对路径（无背景或路径非法时返回 null）。</summary>
    public string? GetBackgroundPath(ChartLibraryItem item) =>
        TryGetStoredPath(item.BackgroundFile, out var path) ? path : null;

    /// <summary>
    /// 把库中副本覆盖回链接源文件（用于"自动保存覆盖复制并链接的原文件"）。
    /// 仅复制并链接项且源文件仍存在时生效，返回是否执行了覆盖。
    /// </summary>
    public bool SyncLinkSource(ChartLibraryItem item)
    {
        if (item.LinkMode != ChartLinkMode.CopyAndLink ||
            string.IsNullOrWhiteSpace(item.LinkedPath) ||
            !File.Exists(item.LinkedPath) ||
            !TryGetStoredPath(item.FileName, out var libraryPath))
        {
            return false;
        }
        File.Copy(libraryPath, item.LinkedPath, overwrite: true);
        return true;
    }

    /// <summary>按保存路径找到对应条目（库内路径或仅链接源路径）。</summary>
    public ChartLibraryItem? FindByPath(string path)
    {
        var full = Path.GetFullPath(path);
        return _items.FirstOrDefault(item =>
            item.LinkMode == ChartLinkMode.LinkOnly
                ? string.Equals(Path.GetFullPath(item.LinkedPath), full, StringComparison.OrdinalIgnoreCase)
                : TryGetStoredPath(item.FileName, out var libraryPath) &&
                  string.Equals(libraryPath, full, StringComparison.OrdinalIgnoreCase));
    }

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

    /// <summary>配置文件（Index.json）绝对路径。</summary>
    public string ConfigPath => _indexPath;

    /// <summary>列出所有包含链接的条目。</summary>
    public IReadOnlyList<ChartLibraryItem> ListLinkedItems() =>
        _items.Where(HasLink).ToList();

    /// <summary>清理失效链接的结果。</summary>
    public sealed record LinkCleanupResult(int ConvertedToLocal, int BrokenLinkOnly);

    /// <summary>预览失效链接：有副本可转为不链接的条目、仅链接已失效的条目。</summary>
    public sealed record InvalidLinkPreview(
        IReadOnlyList<ChartLibraryItem> Convertible,
        IReadOnlyList<ChartLibraryItem> BrokenLinkOnly);

    /// <summary>预览将被清理的失效链接，不修改任何数据。</summary>
    public InvalidLinkPreview PreviewInvalidLinks()
    {
        var invalid = _items.Where(item => HasLink(item) && !File.Exists(item.LinkedPath)).ToList();
        return new InvalidLinkPreview(
            invalid.Where(i => i.LinkMode == ChartLinkMode.CopyAndLink && !string.IsNullOrWhiteSpace(i.FileName)).ToList(),
            invalid.Where(i => i.LinkMode == ChartLinkMode.LinkOnly).ToList());
    }

    /// <summary>预览将被删除库内副本的条目（导入且复制并链接）。</summary>
    public IReadOnlyList<ChartLibraryItem> PreviewCopiedImported() =>
        _items.Where(i =>
            i.Source == ChartLibrarySource.Imported &&
            i.LinkMode == ChartLinkMode.CopyAndLink &&
            !string.IsNullOrWhiteSpace(i.LinkedPath)).ToList();

    /// <summary>
    /// 清理失效链接：链接失效但库内有副本的改为不链接；
    /// 仅链接且源文件失效的不做改动（删除等同于删谱面），由调用方提示用户。
    /// </summary>
    public LinkCleanupResult CleanInvalidLinks()
    {
        var converted = 0;
        var brokenLinkOnly = 0;
        foreach (var item in _items.ToList())
        {
            if (!HasLink(item) || File.Exists(item.LinkedPath))
            {
                continue;
            }
            if (item.LinkMode == ChartLinkMode.CopyAndLink && !string.IsNullOrWhiteSpace(item.FileName))
            {
                item.LinkMode = ChartLinkMode.None;
                item.LinkedPath = string.Empty;
                converted++;
            }
            else if (item.LinkMode == ChartLinkMode.LinkOnly)
            {
                brokenLinkOnly++;
            }
        }
        Save();
        return new LinkCleanupResult(converted, brokenLinkOnly);
    }

    /// <summary>
    /// 删除所有"导入时复制进库"的谱面文件：把 CopyAndLink 条目改为 LinkOnly，
    /// 保留链接（源文件路径不变），仅删除库内副本与背景图。返回处理数量。
    /// </summary>
    public int RemoveCopiedImported()
    {
        var count = 0;
        foreach (var item in _items.Where(i =>
                     i.Source == ChartLibrarySource.Imported &&
                     i.LinkMode == ChartLinkMode.CopyAndLink &&
                     !string.IsNullOrWhiteSpace(i.LinkedPath)).ToList())
        {
            DeleteItemFiles(item);
            item.FileName = string.Empty;
            item.BackgroundFile = string.Empty;
            item.LinkMode = ChartLinkMode.LinkOnly;
            count++;
        }
        Save();
        return count;
    }

    /// <summary>把整个谱面库目录打包为 ZIP（排除旧的 ZIP 避免嵌套）。</summary>
    public void ExportWholeLibrary(string targetZipPath)
    {
        if (File.Exists(targetZipPath))
        {
            File.Delete(targetZipPath);
        }
        System.IO.Compression.ZipFile.CreateFromDirectory(_root, targetZipPath);
    }

    /// <summary>
    /// 更改谱面库位置：先复制到新目录并验证，成功后切换根目录并删除旧目录内容。
    /// 新目录非空且含 Index.json 时拒绝，避免覆盖已有库。
    /// </summary>
    public bool ChangeRoot(string newRoot)
    {
        if (string.IsNullOrWhiteSpace(newRoot))
        {
            return false;
        }
        var target = Path.GetFullPath(newRoot);
        if (string.Equals(target, Path.GetFullPath(_root), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        Directory.CreateDirectory(target);
        if (Directory.EnumerateFileSystemEntries(target).Any())
        {
            return false;
        }

        // 先复制到临时目录验证，全部成功后切换到新位置。
        var staging = Path.Combine(Path.GetDirectoryName(target) ?? target, $".phiedit-library-{Guid.NewGuid():N}");
        try
        {
            CopyDirectory(_root, staging);
            // 校验配置可读。
            var stagingConfig = Path.Combine(staging, Path.GetFileName(_indexPath));
            if (!File.Exists(stagingConfig))
            {
                return false;
            }
            CopyDirectory(staging, target);
            _root = target;
            _chartsDirectory = Path.Combine(target, "Charts");
            _indexPath = Path.Combine(target, "Index.json");
            try { Directory.Delete(_root, recursive: true); } catch { /* 旧目录删除失败不影响切换。 */ }
            return true;
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var dir in Directory.EnumerateDirectories(source))
        {
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
        }
    }

    private static long _nameSequence;

    /// <summary>纯数字文件名：时间戳 ticks + 进程内递增序号，避免特殊字符带来的文件操作麻烦。</summary>
    private static string NewNumericName() =>
        $"{DateTime.UtcNow.Ticks}{Interlocked.Increment(ref _nameSequence)}{ProjectStore.Extension}";

    private string StoreAsProject(string sourcePath)
    {
        var storedName = NewNumericName();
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
