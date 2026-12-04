using System.IO.Compression;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PhiEdit.App.Services;
using PhiEdit.App.Services.Audio;
using PhiEdit.App.Views;
using PhiEdit.Core.Beats;
using PhiEdit.Core.Charts;
using PhiEdit.Core.Editing;
using PhiEdit.Core.IO;
using PhiEdit.Core.Skins;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PhiEdit.App;

/// <summary>
/// 主界面窗口：谱面库、新建/导入谱面、设置（含皮肤管理）。
/// 所有编辑操作都通过打开独立的 EditorWindow 子窗口完成。
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly ChartLibraryStore _library = new();
    private readonly HashSet<string> _durationComputed = new();

    /// <summary>主界面持有的皮肤会话：皮肤库与主界面设置页共用，编辑器窗口从中复制。</summary>
    private readonly EditorSession _skinSession = new();
    private readonly List<NoteSkin> _skinItems = new();

    /// <summary>供编辑器窗口同步的共享皮肤库。</summary>
    public NoteSkinLibrary SharedSkins => _skinSession.Skins;

    public MainWindow()
    {
        InitializeComponent();
        App.LandingWindow = this;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarHost);
        App.ApplyInitialLandingPlacement(this);

        // 谱面库：加载索引、登记示例、补足时长。
        _library.Load();
        var builtinDir = Path.Combine(AppContext.BaseDirectory, "Assets", "SampleCharts");
        _library.EnsureSeeded(builtinDir);
        RefreshLibraryList();

        // Landing 事件：所有编辑入口都打开独立编辑器窗口。
        Landing.SetVersion(App.VersionText);
        Landing.StartRequested += (_, _) => App.OpenEditor(null);
        Landing.NewChartRequested += (_, _) => App.OpenEditor(null);
        Landing.StartCreateRequested += (_, draft) => _ = CreateProjectFromDraft(draft);
        Landing.OpenChartRequested += (_, _) => _ = OpenChartInEditor();
        Landing.PreviewRequested += (_, _) => _ = OpenChartChecked(_library.Items.Count > 0 ? _library.GetPath(_library.Items[0]) : null);
        Landing.SettingsRequested += (_, _) => RefreshSkinList();
        Landing.ExitRequested += (_, _) => Close();
        Landing.ImportSkinRequested += (_, _) => _ = ImportSkin();
        Landing.ApplySkinRequested += (_, _) => ApplySkin();
        Landing.DeleteSkinRequested += (_, _) => DeleteSkin();
        Landing.LandingSkinSelectionChanged += (_, _) => UpdateSkinPreview();
        Landing.LibraryImportRequested += (_, _) => _ = ImportToLibrary();
        Landing.LibraryNewRequested += (_, _) => App.OpenEditor(null);
        Landing.LibraryOpenRequested += (_, item) => _ = OpenChartChecked(_library.GetPath(item));
        Landing.LibraryExportRequested += (_, items) => _ = ExportFromLibrary(items);
        Landing.ConvertToPezRequested += (_, _) => _ = ConvertProjectToPez();
        Landing.ConvertToPezpRequested += (_, _) => _ = ConvertPezToProject();
        Landing.ResourcePackRequested += (_, _) => _ = PickResourcePack();
        Landing.DebugWarningRequested += (_, _) => _ = ShowDebugWarning();
        Landing.DebugCreateBrokenRequested += (_, _) => _ = CreateBrokenProject();
        Landing.BpmView.PickAudioRequested += (_, _) => _ = PickBpmSource();

        BuiltinSkins.Load(_skinSession);
        RefreshSkinList();
        Closed += OnLandingClosed;
    }

    private void OnLandingClosed(object sender, WindowEventArgs args)
    {
        App.LandingWindow = null;
    }

    // ---------------------------------------------------------------- 谱面库

    private void RefreshLibraryList()
    {
        foreach (var item in _library.Items)
        {
            if (item.DurationSeconds <= 0 && !_durationComputed.Contains(item.Id))
            {
                _durationComputed.Add(item.Id);
                var seconds = ChartDurationHelper.ReadDuration(_library.GetPath(item));
                if (seconds > 0)
                {
                    _library.SetDuration(item, seconds);
                }
            }
        }
        Landing.SetLibraryItems(_library.Items, item => _library.GetBackgroundPath(item));
    }

    private async Task ImportToLibrary()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(PhiEdit.Core.IO.ProjectStore.Extension);
        picker.FileTypeFilter.Add(".json");
        picker.FileTypeFilter.Add(".pec");
        picker.FileTypeFilter.Add(".pez");
        picker.FileTypeFilter.Add(".zip");
        InitializeWithWindow.Initialize(picker, GetWindowHandle());
        var file = await picker.PickSingleFileAsync();
        if (file is null)
        {
            return;
        }
        try
        {
            var item = _library.Import(file.Path);
            RefreshLibraryList();
            Landing.SettingsStatus = $"已导入到谱面库：{item.Name}";
        }
        catch (Exception exception)
        {
            Landing.SettingsStatus = $"导入失败：{exception.Message}";
        }
    }

    private async Task ConvertProjectToPez()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(ProjectStore.Extension);
        InitializeWithWindow.Initialize(picker, GetWindowHandle());
        var source = await picker.PickSingleFileAsync();
        if (source is null)
        {
            return;
        }

        var savePicker = new FileSavePicker();
        savePicker.FileTypeChoices.Add(new KeyValuePair<string, IList<string>>("谱面包", new[] { ".pez" }));
        savePicker.SuggestedFileName = Path.GetFileNameWithoutExtension(source.Name);
        InitializeWithWindow.Initialize(savePicker, GetWindowHandle());
        var target = await savePicker.PickSaveFileAsync();
        if (target is null)
        {
            return;
        }

        try
        {
            ProjectStore.ToPez(source.Path, target.Path);
            Landing.ConvertStatus = $"转换成功：{Path.GetFileName(source.Name)} → {target.Name}";
        }
        catch (Exception exception)
        {
            Landing.ConvertStatus = $"转换失败：{exception.Message}";
        }
    }

    private async Task ConvertPezToProject()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".pez");
        picker.FileTypeFilter.Add(".zip");
        InitializeWithWindow.Initialize(picker, GetWindowHandle());
        var source = await picker.PickSingleFileAsync();
        if (source is null)
        {
            return;
        }

        var savePicker = new FileSavePicker();
        savePicker.FileTypeChoices.Add(new KeyValuePair<string, IList<string>>("项目工程", new[] { ProjectStore.Extension }));
        savePicker.SuggestedFileName = Path.GetFileNameWithoutExtension(source.Name);
        InitializeWithWindow.Initialize(savePicker, GetWindowHandle());
        var target = await savePicker.PickSaveFileAsync();
        if (target is null)
        {
            return;
        }

        try
        {
            ProjectStore.FromPez(source.Path, target.Path);
            Landing.ConvertStatus = $"转换成功：{Path.GetFileName(source.Name)} → {target.Name}";
        }
        catch (Exception exception)
        {
            Landing.ConvertStatus = $"转换失败：{exception.Message}";
        }
    }

    private async Task PickResourcePack()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".zip");
        InitializeWithWindow.Initialize(picker, GetWindowHandle());
        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            Landing.SetResourcePack(file.Path);
        }
    }

    private async Task ShowDebugWarning()
    {
        try
        {
            var dialog = new ContentDialog
            {
                Title = "警告",
                Content = "这是一个调试用警告弹窗，用于验证错误提示的显示效果。",
                PrimaryButtonText = "确定",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = Content.XamlRoot,
            };
            await dialog.ShowAsync();
        }
        catch (Exception exception)
        {
            Landing.DebugStatus = $"弹窗失败：{exception.Message}";
        }
    }

    /// <summary>调试：清空谱面库，并用 Desultory Signals(AT) 生成一个哈希故意出错的工程。</summary>
    private async Task CreateBrokenProject()
    {
        const string sourceName = "Desultory Signals(AT).zip";
        var source = Path.Combine("D:\\download", sourceName);
        if (!File.Exists(source))
        {
            Landing.DebugStatus = $"找不到源文件：{source}";
            return;
        }

        try
        {
            _library.ClearAll();
            var temp = Path.Combine(Path.GetTempPath(), $"broken-{Guid.NewGuid():N}{ProjectStore.Extension}");
            ProjectStore.FromPez(source, temp);

            // 直接篡改包内 chart.json，不更新 info.json 的哈希，制造校验失败。
            using (var stream = File.Open(temp, FileMode.Open, FileAccess.ReadWrite))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Update))
            {
                var chartEntry = zip.Entries.FirstOrDefault(entry =>
                    entry.FullName.Equals(ProjectStore.ChartName, StringComparison.OrdinalIgnoreCase));
                if (chartEntry is not null)
                {
                    chartEntry.Delete();
                    var broken = zip.CreateEntry(ProjectStore.ChartName, CompressionLevel.Optimal);
                    using var writer = new StreamWriter(broken.Open(), new UTF8Encoding(false));
                    writer.Write("{ \"RpeVersion\": 240 }");
                }
            }

            var item = _library.Import(temp);
            File.Delete(temp);
            RefreshLibraryList();
            Landing.DebugStatus = $"已清空谱面库并生成错误谱面：{item.Name}（打开时将触发哈希校验弹窗）";
        }
        catch (Exception exception)
        {
            Landing.DebugStatus = $"生成失败：{exception.Message}";
        }
        await Task.CompletedTask;
    }

    /// <summary>从开始页草稿创建 .pezp 工程：写入谱面信息、主音频、其他音频与封面，存库并打开编辑器。</summary>
    private async Task CreateProjectFromDraft(StartChartDraft draft)
    {
        try
        {
            var document = new ChartDocument
            {
                SongName = draft.Name,
                SongArtist = draft.Author,
                ChartName = "Default",
                Difficulty = draft.Difficulty,
                SongFilename = string.IsNullOrWhiteSpace(draft.MainMusicPath)
                    ? string.Empty
                    : Path.GetFileName(draft.MainMusicPath),
                Background = string.IsNullOrWhiteSpace(draft.CoverPath)
                    ? string.Empty
                    : Path.GetFileName(draft.CoverPath),
                OffsetMilliseconds = 0,
            };
            document.BpmList.Clear();
            document.BpmList.Add(new TempoPoint(Beat.Zero, draft.MainBpm > 0 ? draft.MainBpm : 120));
            for (var i = 1; i < draft.LineCount; i++)
            {
                document.AddLine();
            }

            var manifest = new ProjectStore.Manifest
            {
                Name = draft.Name,
                Artist = draft.Author,
                Charter = "Default",
                Difficulty = draft.Difficulty,
                MainAudio = document.SongFilename,
                Cover = document.Background,
            };
            var project = ProjectStore.CreateFromChart(RpeJson.Write(document), manifest);

            if (!string.IsNullOrWhiteSpace(draft.MainMusicPath) && File.Exists(draft.MainMusicPath))
            {
                project.Assets.Add($"audio/{Path.GetFileName(draft.MainMusicPath)}", await File.ReadAllBytesAsync(draft.MainMusicPath));
                project.Manifest.MainAudio = $"audio/{Path.GetFileName(draft.MainMusicPath)}";
                document.SongFilename = project.Manifest.MainAudio;
            }
            if (!string.IsNullOrWhiteSpace(draft.CoverPath) && File.Exists(draft.CoverPath))
            {
                project.Assets.Add($"cover{Path.GetExtension(draft.CoverPath)}", await File.ReadAllBytesAsync(draft.CoverPath));
                project.Manifest.Cover = $"cover{Path.GetExtension(draft.CoverPath)}";
                document.Background = project.Manifest.Cover;
            }
            foreach (var other in draft.OtherMusic)
            {
                if (string.IsNullOrWhiteSpace(other.Path) || !File.Exists(other.Path))
                {
                    continue;
                }
                var name = $"audio/other/{Path.GetFileName(other.Path)}";
                project.Assets.Add(name, await File.ReadAllBytesAsync(other.Path));
                project.Manifest.OtherAudio.Add(new ProjectStore.AudioTrack
                {
                    Name = name,
                    OffsetMilliseconds = 0,
                    Volume = 1,
                });
            }
            project.Manifest.UseOtherAudio = project.Manifest.OtherAudio.Count > 0;
            if (!string.IsNullOrWhiteSpace(draft.ResourcePackPath) && File.Exists(draft.ResourcePackPath))
            {
                var name = $"skin/{Path.GetFileName(draft.ResourcePackPath)}";
                project.Assets.Add(name, await File.ReadAllBytesAsync(draft.ResourcePackPath));
                project.Manifest.Skins.Add(name);
                project.Manifest.UseSkin = true;
            }

            // 资源名确定后重写谱面 JSON，保证 SongFilename / Background 与包内路径一致。
            project.ChartJson = RpeJson.Write(document);
            var item = _library.CreateProject(project, draft.Name);
            RefreshLibraryList();
            Landing.SettingsStatus = $"已创建项目：{item.Name}";
            App.OpenEditor(_library.GetPath(item));
        }
        catch (Exception exception)
        {
            Landing.SettingsStatus = $"创建失败：{exception.Message}";
        }
    }

    private async Task ExportFromLibrary(IReadOnlyList<ChartLibraryItem> items)
    {
        if (items.Count == 0)
        {
            return;
        }
        if (items.Count == 1)
        {
            var item = items[0];
            var savePicker = new FileSavePicker();
            savePicker.FileTypeChoices.Add(new KeyValuePair<string, IList<string>>("谱面文件", new[] { Path.GetExtension(item.FileName) }));
            savePicker.SuggestedFileName = string.IsNullOrWhiteSpace(item.Name) ? "chart" : item.Name;
            InitializeWithWindow.Initialize(savePicker, GetWindowHandle());
            var file = await savePicker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }
            try
            {
                _library.Export(item, file.Path);
                Landing.SettingsStatus = $"已导出：{file.Name}";
            }
            catch (Exception exception)
            {
                Landing.SettingsStatus = $"导出失败：{exception.Message}";
            }
            return;
        }

        var folderPicker = new FolderPicker();
        folderPicker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(folderPicker, GetWindowHandle());
        var folder = await folderPicker.PickSingleFolderAsync();
        if (folder is null)
        {
            return;
        }
        try
        {
            var exported = 0;
            foreach (var item in items)
            {
                _library.Export(item, Path.Combine(folder.Path, item.FileName));
                exported++;
            }
            Landing.SettingsStatus = $"已导出 {exported} 个谱面到 {folder.Name}";
        }
        catch (Exception exception)
        {
            Landing.SettingsStatus = $"导出失败：{exception.Message}";
        }
    }

    /// <summary>
    /// 在主界面校验工程后打开编辑器：有问题时弹决策窗，
    /// 取消则不打开，忽略并继续则照常打开。
    /// </summary>
    private async Task OpenChartChecked(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            App.OpenEditor(null);
            return;
        }

        if (Path.GetExtension(path).Equals(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase))
        {
            var problems = ProjectValidator.Validate(path);
            if (problems.Count > 0)
            {
                var dialog = new ContentDialog
                {
                    Title = "谱面工程存在问题",
                    Content = string.Join("\n", problems) +
                              "\n\n继续打开可能会产生难以预料的后果",
                    PrimaryButtonText = "取消",
                    SecondaryButtonText = "忽略并继续",
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = Content.XamlRoot,
                };
                var result = await dialog.ShowAsync();
                if (result == ContentDialogResult.Primary)
                {
                    return;
                }
            }
        }

        App.OpenEditor(path);
    }

    private async Task OpenChartInEditor()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(ProjectStore.Extension);
        picker.FileTypeFilter.Add(".json");
        picker.FileTypeFilter.Add(".pec");
        picker.FileTypeFilter.Add(".pez");
        picker.FileTypeFilter.Add(".zip");
        InitializeWithWindow.Initialize(picker, GetWindowHandle());
        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            await OpenChartChecked(file.Path);
        }
    }

    /// <summary>主界面设置页显示设置（编辑器窗口的设置按钮会转到这里）。</summary>
    public void ShowLandingSettings()
    {
        Landing.Select("settings-home");
        RefreshSkinList();
        Activate();
    }

    // ---------------------------------------------------------------- 皮肤管理

    private void RefreshSkinList()
    {
        _skinItems.Clear();
        Landing.SkinListView.Items.Clear();
        foreach (var skin in _skinSession.Skins.Skins)
        {
            _skinItems.Add(skin);
            Landing.SkinListView.Items.Add($"{skin.Info.Name} · {skin.Info.Author}");
        }
        if (_skinSession.Skins.Active is not null)
        {
            for (var i = 0; i < _skinItems.Count; i++)
            {
                if (_skinItems[i].Id == _skinSession.Skins.Active.Id)
                {
                    Landing.SkinListView.SelectedIndex = i;
                    break;
                }
            }
        }
    }

    private void UpdateSkinPreview()
    {
        var index = Landing.SkinListView.SelectedIndex;
        if (index < 0 || index >= _skinItems.Count)
        {
            return;
        }
        var skin = _skinItems[index];
        Landing.SkinPreview = $"名称：{skin.Info.Name}\n作者：{skin.Info.Author}";
        Landing.SkinDescriptionText = string.IsNullOrWhiteSpace(skin.Info.Description) ? "（无说明）" : skin.Info.Description;
    }

    private async Task ImportSkin()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".zip");
        InitializeWithWindow.Initialize(picker, GetWindowHandle());
        var file = await picker.PickSingleFileAsync();
        if (file is null)
        {
            return;
        }
        try
        {
            var archive = await File.ReadAllBytesAsync(file.Path);
            var skin = NoteSkin.FromZip(archive, NoteSkin.ComputeId(NoteSkin.ReadArchive(archive)));
            _skinSession.Skins.Add(skin);
            _skinSession.Skins.Activate(skin.Id);
            RefreshSkinList();
            App.NotifySkinsChanged();
            Landing.SettingsStatus = $"已导入资源包：{skin.Info.Name}";
        }
        catch (Exception exception)
        {
            Landing.SettingsStatus = $"资源包导入失败：{exception.Message}";
        }
    }

    private void ApplySkin()
    {
        var index = Landing.SkinListView.SelectedIndex;
        if (index < 0 || index >= _skinItems.Count)
        {
            Landing.SettingsStatus = "请先选择一个资源包。";
            return;
        }
        var skin = _skinItems[index];
        _skinSession.Skins.Activate(skin.Id);
        App.NotifySkinsChanged();
        Landing.SettingsStatus = $"已应用皮肤：{skin.Info.Name}";
    }

    private void DeleteSkin()
    {
        var index = Landing.SkinListView.SelectedIndex;
        if (index < 0 || index >= _skinItems.Count)
        {
            Landing.SettingsStatus = "请先选择一个资源包。";
            return;
        }
        var skin = _skinItems[index];
        if (skin.IsBuiltin)
        {
            Landing.SettingsStatus = "内置资源包不可删除。";
            return;
        }
        _skinSession.Skins.Remove(skin.Id);
        RefreshSkinList();
        App.NotifySkinsChanged();
        Landing.SettingsStatus = $"已删除资源包：{skin.Info.Name}";
    }

    // ---------------------------------------------------------------- BPM 计算器

    /// <summary>让用户选择 BPM 计算器的分析源音频文件。</summary>
    private async Task PickBpmSource()
    {
        var picker = new FileOpenPicker();
        foreach (var extension in BpmAnalysisService.AudioExtensions)
        {
            picker.FileTypeFilter.Add(extension);
        }

        InitializeWithWindow.Initialize(picker, GetWindowHandle());
        var file = await picker.PickSingleFileAsync();
        if (file is null)
        {
            return;
        }

        Landing.BpmView.LoadFileAsync(file.Path);
    }

    private IntPtr GetWindowHandle() => WindowNative.GetWindowHandle(this);
}
