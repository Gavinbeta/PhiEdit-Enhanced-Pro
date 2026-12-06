using System.IO.Compression;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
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
    private readonly MicaHelper _mica;

    /// <summary>一条右上角非打断提醒。</summary>
    private sealed class ToastEntry
    {
        public required Border Card { get; init; }
        public required Border Progress { get; init; }
        public required FrameworkElement Track { get; init; }
        public double Elapsed;
        public double Duration;
    }

    /// <summary>右上角非打断提醒的自动关闭计时器（驱动全部进度条）。</summary>
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _toastTimer;
    private readonly List<ToastEntry> _toasts = new();

    /// <summary>主界面持有的皮肤会话：皮肤库与主界面设置页共用，编辑器窗口从中复制。</summary>
    private readonly EditorSession _skinSession = new();
    private readonly List<NoteSkin> _skinItems = new();

    /// <summary>供编辑器窗口同步的共享皮肤库。</summary>
    public NoteSkinLibrary SharedSkins => _skinSession.Skins;

    /// <summary>供设置页读取/操作的共享谱面库。</summary>
    public ChartLibraryStore SharedLibrary => _library;

    public MainWindow()
    {
        InitializeComponent();
        App.LandingWindow = this;
        _mica = new MicaHelper(this);

        // 启动时确保设置配置文件存在且包含全部默认值（首次启动一次性创建）。
        PhiEdit.App.Services.SettingsStore.InitializeIfMissing(Landing.CollectDefaultValues());
        // 云母透明度默认值迁移：旧默认（30/40、100/55）统一过渡到 70/50。
        MigrateDefault("appearance.translucent.background-opacity", "30", "70");
        MigrateDefault("appearance.translucent.background-opacity", "100", "70");
        MigrateDefault("appearance.translucent.card-opacity", "40", "50");
        MigrateDefault("appearance.translucent.card-opacity", "55", "50");

        _toastTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        _toastTimer.Interval = TimeSpan.FromMilliseconds(50);
        _toastTimer.Tick += (_, _) =>
        {
            foreach (var toast in _toasts.ToList())
            {
                toast.Elapsed += 0.05;
                if (toast.Elapsed >= toast.Duration)
                {
                    ToastHost.Children.Remove(toast.Card);
                    _toasts.Remove(toast);
                    continue;
                }
                var ratio = Math.Clamp(1 - toast.Elapsed / toast.Duration, 0, 1);
                toast.Progress.Width = Math.Max(0, toast.Track.ActualWidth * ratio);
            }
            if (_toasts.Count == 0)
            {
                _toastTimer.Stop();
            }
        };

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarHost);
        ApplyMica();
        SettingsStore.Changed += OnSettingChanged;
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
        Landing.DevEditorRequested += (_, _) => App.OpenEditor(null);
        Landing.ImportSkinRequested += (_, _) => _ = ImportSkin();
        Landing.ApplySkinRequested += (_, _) => ApplySkin();
        Landing.DeleteSkinRequested += (_, _) => DeleteSkin();
        Landing.LandingSkinSelectionChanged += (_, _) => UpdateSkinPreview();
        Landing.LibraryImportRequested += (_, _) => _ = ImportToLibrary();
        Landing.LibraryNewRequested += (_, _) => App.OpenEditor(null);
        Landing.LibraryOpenRequested += (_, item) => _ = OpenLibraryChart(item);
        Landing.LibraryExportRequested += (_, items) => _ = ExportFromLibrary(items);
        Landing.LibraryDeleteRequested += (_, items) => _ = DeleteFromLibrary(items);
        Landing.LibraryOpenLocationRequested += (_, _) => OpenLibraryLocation();
        Landing.LibraryExportAllRequested += (_, _) => _ = ExportWholeLibrary();
        Landing.LibraryListLinksRequested += (_, _) => _ = ListLibraryLinks();
        Landing.LibraryCleanLinksRequested += (_, _) => _ = CleanInvalidLibraryLinks();
        Landing.LibraryRemoveCopiedRequested += (_, _) => _ = RemoveCopiedLibraryCharts();
        Landing.LibraryChangeLocationRequested += (_, _) => _ = ChangeLibraryLocation();
        Landing.ConvertToPezRequested += (_, _) => _ = ConvertProjectToPez();
        Landing.ConvertToPezpRequested += (_, _) => _ = ConvertPezToProject();
        Landing.ResourcePackRequested += (_, _) => _ = PickResourcePack();
        Landing.DebugWarningRequested += (_, _) => _ = ShowDebugWarning();
        Landing.DebugToastRequested += (_, _) => ShowToast("这是一条非打断性提醒，将在数秒后自动关闭。", 6);
        Landing.DebugErrorRequested += (_, _) => _ = ShowDebugError();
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

    /// <summary>导入模式设为"每次都询问"时，弹出选择框；返回 null 表示取消导入。</summary>
    private async Task<string?> AskImportMode()
    {
        var combo = new ComboBox
        {
            ItemsSource = new[]
            {
                "仅链接到该谱面", "复制一份到谱面库存储并链接", "复制一份但不链接",
            },
            SelectedIndex = 1,
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
        };
        var dialog = new ContentDialog
        {
            Title = "导入 .pezp 谱面工程文件",
            Content = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = "请选择导入方式：", TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap },
                    combo,
                },
            },
            PrimaryButtonText = "导入",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary
            ? combo.SelectedItem as string
            : null;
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
            var isProject = Path.GetExtension(file.Path).Equals(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase);
            string? mode = null;
            if (isProject)
            {
                mode = PhiEdit.App.Services.SettingsStore.Get("library.import-mode");
                if (mode == "每次都询问")
                {
                    var asked = await AskImportMode();
                    if (asked is null)
                    {
                        return;
                    }
                    mode = asked;
                }
            }
            else
            {
                // 非 .pezp 一律转为 .pezp 直接存库，不链接；不弹询问，改用非打断提醒。
                ShowToast("该谱面不是 .pezp 工程，将直接转为 .pezp 导入谱面库（不链接）。");
            }
            var item = _library.Import(file.Path, mode);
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

    /// <summary>
    /// 右上角非打断提醒：主题色描边 + 关闭进度条，进度走完自动关闭，不阻挡其他操作。
    /// 多条提醒以列表显示，最新的一条在最上方。
    /// 与打断性警告/报错（ContentDialog）区分使用。
    /// </summary>
    private void ShowToast(string message, int seconds = 4)
    {
        var accent = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        var track = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["StrokeBrush"];

        var progressBar = new Border
        {
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch,
            Background = accent,
            Width = 0,
        };
        var progressTrack = new Grid { Height = 3, Background = track, Children = { progressBar } };
        var card = new Border
        {
            Padding = new Thickness(16, 12, 16, 10),
            CornerRadius = new CornerRadius(8),
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["ElevatedBrush"],
            BorderBrush = accent,
            BorderThickness = new Thickness(2),
            Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = message,
                        FontSize = 13,
                        TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                        Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextPrimaryBrush"],
                    },
                    progressTrack,
                },
            },
        };

        var entry = new ToastEntry
        {
            Card = card,
            Progress = progressBar,
            Track = progressTrack,
            Duration = Math.Max(1, seconds),
        };
        _toasts.Insert(0, entry);
        ToastHost.Children.Insert(0, card);
        ToastHost.UpdateLayout();
        progressBar.Width = progressTrack.ActualWidth;
        _toastTimer.Start();
    }

    private async Task ShowDebugError()
    {
        try
        {
            var dialog = SettingDialogs.CreateError("错误", "这是一个调试用报错弹窗，用于验证红色加粗标题与强制红色强调按钮的显示效果。");
            dialog.XamlRoot = Content.XamlRoot;
            await dialog.ShowAsync();
        }
        catch (Exception exception)
        {
            Landing.DebugStatus = $"弹窗失败：{exception.Message}";
        }
    }

    private async Task ShowDebugWarning()
    {
        try
        {
            var dialog = SettingDialogs.CreateWarning("警告", "这是一个调试用警告弹窗，用于验证警告提示的显示效果。");
            dialog.XamlRoot = Content.XamlRoot;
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
                SongArtist = draft.Composer,
                ChartName = draft.Charter,
                Illustration = draft.Illustrator,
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
                Artist = draft.Composer,
                Charter = string.IsNullOrWhiteSpace(draft.Charter) ? "Default" : draft.Charter,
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

    /// <summary>
    /// 删除谱面（单选/批量）：先列出将删除的项目与处理方式，确认后按设置执行。
    /// 支持移动到回收站、直接删除、软删除三种方式。
    /// </summary>
    private async Task DeleteFromLibrary(IReadOnlyList<ChartLibraryItem> items)
    {
        if (items.Count == 0)
        {
            return;
        }
        var mode = PhiEdit.App.Services.SettingsStore.Get("library.delete-mode", "移动到回收站（若可能）");
        var alsoLinked = string.Equals(
            PhiEdit.App.Services.SettingsStore.Get("library.delete-linked", "关"), "开", StringComparison.Ordinal);
        var modeText = mode switch
        {
            "直接删除" => "直接删除",
            "软删除（不显示该谱面）" => "软删除（文件保留，仅不显示）",
            _ => "移动到回收站（若可能）",
        };

        var lines = items.Select(item =>
        {
            var file = _library.GetLibraryFilePath(item);
            var where = string.IsNullOrWhiteSpace(file) ? "仅链接（库内无文件）" : file;
            var link = ChartLibraryStore.HasLink(item) ? $"\n      源文件：{item.LinkedPath}" : "";
            return $"  · {item.Name}\n      {where}{link}";
        });
        var confirm = new ContentDialog
        {
            Title = $"确认删除谱面（{items.Count} 项）",
            Content = new ScrollViewer
            {
                Content = new TextBlock
                {
                    Text = $"处理方式：{modeText}" +
                           (alsoLinked && mode != "软删除（不显示该谱面）" ? "\n同时删除链接的谱面（若可能）" : "") +
                           "\n\n以下谱面将被删除：\n\n" + string.Join("\n", lines) + "\n\n是否继续？",
                    TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                },
                MaxHeight = 360,
            },
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
        };
        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var removed = 0;
        foreach (var item in items.ToList())
        {
            try
            {
                if (mode == "软删除（不显示该谱面）")
                {
                    _library.SoftDelete(item.Id);
                    removed++;
                    continue;
                }

                var file = _library.GetLibraryFilePath(item);
                var recycleOk = true;
                if (!string.IsNullOrWhiteSpace(file) && mode != "直接删除")
                {
                    recycleOk = PhiEdit.App.Services.RecycleBin.SendToRecycleBin(file);
                    if (!recycleOk)
                    {
                        var ask = new ContentDialog
                        {
                            Title = "无法移动到回收站",
                            Content = $"无法把「{item.Name}」移动到回收站，可能该文件位于不支持回收站的位置。\n请选择处理方式。",
                            PrimaryButtonText = "直接删除",
                            SecondaryButtonText = "忽略",
                            CloseButtonText = "取消",
                            DefaultButton = ContentDialogButton.Close,
                            XamlRoot = Content.XamlRoot,
                        };
                        var answer = await ask.ShowAsync();
                        if (answer == ContentDialogResult.Secondary)
                        {
                            continue;
                        }
                        if (answer != ContentDialogResult.Primary)
                        {
                            break;
                        }
                    }
                }
                _library.Remove(item.Id);
                removed++;

                if (alsoLinked && ChartLibraryStore.HasLink(item) && !string.IsNullOrWhiteSpace(item.LinkedPath))
                {
                    try
                    {
                        if (mode == "直接删除" || recycleOk)
                        {
                            var linkOk = mode != "直接删除"
                                ? PhiEdit.App.Services.RecycleBin.SendToRecycleBin(item.LinkedPath)
                                : true;
                            if (linkOk && File.Exists(item.LinkedPath))
                            {
                                File.Delete(item.LinkedPath);
                            }
                        }
                    }
                    catch { /* 链接源文件删除失败不影响库条目删除。 */ }
                }
            }
            catch (Exception exception)
            {
                Landing.SettingsStatus = $"删除「{item.Name}」失败：{exception.Message}";
            }
        }
        RefreshLibraryList();
        Landing.SettingsStatus = $"已删除 {removed} 个谱面" + (alsoLinked ? "（含链接源文件，若可删）" : "");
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
    /// <summary>在资源管理器中打开谱面库文件夹。</summary>
    private void OpenLibraryLocation()
    {
        var root = _library.Root;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            Landing.SettingsStatus = "谱面库位置为空，无法进行任何谱面文件操作。";
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = root,
                UseShellExecute = true,
            });
        }
        catch (Exception exception)
        {
            Landing.SettingsStatus = $"打开失败：{exception.Message}";
        }
    }

    /// <summary>把整个谱面库目录打包为 ZIP 放到用户选择的位置。</summary>
    private async Task ExportWholeLibrary()
    {
        if (!Directory.Exists(_library.Root))
        {
            Landing.SettingsStatus = "谱面库位置为空，无法进行任何谱面文件操作。";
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
            var zipPath = Path.Combine(folder.Path, $"PhiEditLibrary-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
            _library.ExportWholeLibrary(zipPath);
            Landing.SettingsStatus = $"已导出整个谱面库：{zipPath}";
        }
        catch (Exception exception)
        {
            Landing.SettingsStatus = $"导出失败：{exception.Message}";
        }
    }

    /// <summary>列出所有含链接的条目及其源路径，供用户确认。</summary>
    private async Task ListLibraryLinks()
    {
        var links = _library.ListLinkedItems();
        var text = links.Count == 0
            ? "当前没有谱面链接。"
            : string.Join("\n", links.Select(item =>
                $"{item.Name} [{item.LinkMode}]\n  {item.LinkedPath}"));
        var dialog = new ContentDialog
        {
            Title = $"谱面链接列表（{links.Count}）",
            Content = new ScrollViewer
            {
                Content = new TextBlock { Text = text, TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap },
                MaxHeight = 360,
            },
            CloseButtonText = "关闭",
            XamlRoot = Content.XamlRoot,
        };
        await dialog.ShowAsync();
    }

    /// <summary>清理失效链接：先列出将受影响的项目，用户确认后才执行。</summary>
    private async Task CleanInvalidLibraryLinks()
    {
        var preview = _library.PreviewInvalidLinks();
        if (preview.Convertible.Count == 0 && preview.BrokenLinkOnly.Count == 0)
        {
            var none = new ContentDialog
            {
                Title = "清理失效链接",
                Content = "当前没有失效的谱面链接。",
                CloseButtonText = "知道了",
                XamlRoot = Content.XamlRoot,
            };
            await none.ShowAsync();
            return;
        }

        var lines = new List<string>();
        if (preview.Convertible.Count > 0)
        {
            lines.Add("以下条目将改为不链接（库内副本保留）：");
            lines.AddRange(preview.Convertible.Select(i => $"  · {i.Name}  →  {i.LinkedPath}"));
        }
        if (preview.BrokenLinkOnly.Count > 0)
        {
            lines.Add("");
            lines.Add("以下仅链接谱面的源文件已不存在，不会自动删除（删除等同于删谱面）：");
            lines.AddRange(preview.BrokenLinkOnly.Select(i => $"  · {i.Name}  →  {i.LinkedPath}"));
        }

        var confirm = new ContentDialog
        {
            Title = "确认清理失效链接",
            Content = new ScrollViewer
            {
                Content = new TextBlock
                {
                    Text = string.Join("\n", lines) +
                           "\n\n是否继续清理（仅处理上述第一类）？",
                    TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                },
                MaxHeight = 360,
            },
            PrimaryButtonText = preview.Convertible.Count > 0 ? "确认清理" : null,
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
        };
        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var result = _library.CleanInvalidLinks();
        RefreshLibraryList();
        var done = new ContentDialog
        {
            Title = "清理完成",
            Content = $"已将 {result.ConvertedToLocal} 个失效链接转为不链接（库内副本保留）。" +
                      (result.BrokenLinkOnly > 0
                          ? $"\n\n另有 {result.BrokenLinkOnly} 个仅链接谱面的源文件不存在，未做处理。"
                          : ""),
            CloseButtonText = "知道了",
            XamlRoot = Content.XamlRoot,
        };
        await done.ShowAsync();
    }

    /// <summary>删除库内复制的谱面：先列出将被处理的项目，用户确认后才执行。</summary>
    private async Task RemoveCopiedLibraryCharts()
    {
        var preview = _library.PreviewCopiedImported();
        if (preview.Count == 0)
        {
            var none = new ContentDialog
            {
                Title = "删除库内复制的谱面",
                Content = "当前没有“导入时复制进库”的谱面。",
                CloseButtonText = "知道了",
                XamlRoot = Content.XamlRoot,
            };
            await none.ShowAsync();
            return;
        }

        var list = string.Join("\n", preview.Select(i =>
            $"  · {i.Name}\n      副本：{i.FileName}\n      链接：{i.LinkedPath}"));
        var confirm = new ContentDialog
        {
            Title = $"确认删除库内副本（{preview.Count} 项）",
            Content = new ScrollViewer
            {
                Content = new TextBlock
                {
                    Text = "以下谱面的库内副本将被删除，链接保留（改为仅链接模式），源文件不受影响：\n\n" +
                           list + "\n\n是否继续？",
                    TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                },
                MaxHeight = 360,
            },
            PrimaryButtonText = "删除副本",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot,
        };
        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }
        var count = _library.RemoveCopiedImported();
        RefreshLibraryList();
        Landing.SettingsStatus = $"已删除 {count} 个库内复制的谱面，链接已保留。";
    }

    /// <summary>更改谱面库位置：选空文件夹后整体迁移。</summary>
    private async Task ChangeLibraryLocation()
    {
        var current = _library.Root;
        if (string.IsNullOrWhiteSpace(current))
        {
            Landing.SettingsStatus = "谱面库位置为空，无法进行任何谱面文件操作。";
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
        if (!_library.ChangeRoot(folder.Path))
        {
            var fail = new ContentDialog
            {
                Title = "更改谱面库位置失败",
                Content = "目标文件夹非空或不可写，请选择空文件夹。",
                CloseButtonText = "知道了",
                XamlRoot = Content.XamlRoot,
            };
            await fail.ShowAsync();
            return;
        }
        _durationComputed.Clear();
        RefreshLibraryList();
        Landing.SettingsStatus = $"谱面库位置已更改为：{_library.Root}";
    }

    /// <summary>
    /// 打开谱面库条目：仅链接模式先在临时目录创建工作副本，
    /// 保存后覆盖回源文件并删除临时文件；其余模式直接编辑库文件。
    /// </summary>
    private async Task OpenLibraryChart(ChartLibraryItem item)
    {
        if (item.LinkMode == ChartLinkMode.LinkOnly)
        {
            var tempPath = _library.GetTempPath(item);
            // 已打开同一链接谱面时只激活原窗口，避免覆盖被编辑器占用的临时文件。
            if (App.IsEditorOpen(tempPath))
            {
                App.OpenEditor(tempPath);
                return;
            }
            try
            {
                tempPath = _library.CreateTempCopy(item);
            }
            catch (Exception exception)
            {
                Landing.SettingsStatus = $"打开链接谱面失败：{exception.Message}";
                return;
            }
            await OpenChartChecked(tempPath, item, tempPath);
            return;
        }
        await OpenChartChecked(_library.GetPath(item), item);
    }

    private async Task OpenChartChecked(string? path, ChartLibraryItem? libraryItem = null, string? tempPath = null)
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

        var editor = App.OpenEditor(path);
        if (editor is not null && libraryItem is not null)
        {
            editor.FileSaved += (_, savedPath) => OnLibraryChartSaved(libraryItem, savedPath, tempPath);
            if (tempPath is not null)
            {
                editor.Closed += (_, _) =>
                {
                    try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                };
            }
        }
    }

    /// <summary>
    /// 库谱面保存后：仅链接项覆盖回源并删除临时文件；
    /// 复制并链接项按设置决定是否把库内副本覆盖回源文件。
    /// </summary>
    private void OnLibraryChartSaved(ChartLibraryItem item, string savedPath, string? tempPath)
    {
        try
        {
            if (item.LinkMode == ChartLinkMode.LinkOnly && tempPath is not null)
            {
                if (_library.CommitTempAndDelete(item, tempPath))
                {
                    Landing.SettingsStatus = $"已保存并覆盖链接源文件：{item.LinkedPath}";
                }
                return;
            }
            if (item.LinkMode == ChartLinkMode.CopyAndLink &&
                string.Equals(PhiEdit.App.Services.SettingsStore.Get("editor.save-overwrite-link", "开"), "开", StringComparison.Ordinal) &&
                _library.SyncLinkSource(item))
            {
                Landing.SettingsStatus = $"已覆盖链接源文件：{item.LinkedPath}";
            }
        }
        catch (Exception exception)
        {
            Landing.SettingsStatus = $"覆盖链接源文件失败：{exception.Message}";
        }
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

    private static void MigrateDefault(string key, string oldValue, string newValue)
    {
        var current = SettingsStore.Get(key, oldValue);
        if (current == oldValue)
        {
            SettingsStore.Set(key, newValue);
        }
    }

    /// <summary>
    /// 按设置应用主界面云母背景与透明度。背景/卡片透明度取值范围 0-100，
    /// 数值越大越透明；关闭云母时恢复纯色背景。
    /// </summary>
    private void ApplyMica()
    {
        var enabled = SettingsStore.IsOn("appearance.translucent", true);
        // Mica 保持 Dark 主题（Light 会把整个 UI 染成灰白）；用 TintColor 提亮并透出壁纸色调。
        // 背景透明度越高，tint 的 Alpha 越低、亮度越高，壁纸越明显。
        const double defaultBackgroundOpacity = 70;
        const double defaultCardOpacity = 50;
        var bgOpacity = SettingsStore.GetNumber("appearance.translucent.background-opacity", defaultBackgroundOpacity);
        var cardOpacity = SettingsStore.GetNumber("appearance.translucent.card-opacity", defaultCardOpacity);
        var tintAlpha = (byte)Math.Round(120 * (1 - Math.Clamp(bgOpacity, 0, 100) / 100.0) + 40);
        var tint = Windows.UI.Color.FromArgb(tintAlpha, 0x3A, 0x36, 0x42);
        var active = _mica.Apply(enabled, tint);
        var bgAlpha = active ? OpacityToAlpha(bgOpacity) : (byte)255;
        var cardAlpha = active ? OpacityToAlpha(cardOpacity) : (byte)255;
        SetBrushAlpha("MicaBackdropBrush", 0x15, 0x15, 0x17, bgAlpha);
        SetBrushAlpha("MicaSurfaceBrush", 0x1E, 0x1E, 0x21, cardAlpha);
        SetBrushAlpha("MicaSurfaceAltBrush", 0x26, 0x26, 0x2A, cardAlpha);
        SetBrushAlpha("MicaElevatedBrush", 0x2E, 0x2E, 0x33, cardAlpha);
        // 分组父行高亮背景同样受卡片透明度控制，避免组内出现不受控的不透明块。
        SetBrushAlpha("SettingsParentBrush", 0x41, 0x41, 0x48, cardAlpha);
        Landing.SetBackdropTransparent(active);
    }

    /// <summary>透明度百分比（0=不透明，100=全透明）转换为画刷 Alpha 字节。</summary>
    private static byte OpacityToAlpha(double opacity) =>
        (byte)Math.Round(255 * (1 - Math.Clamp(opacity, 0, 100) / 100.0));

    private static void SetBrushAlpha(string key, byte r, byte g, byte b, byte alpha)
    {
        if (Application.Current.Resources[key] is SolidColorBrush brush)
        {
            brush.Color = Windows.UI.Color.FromArgb(alpha, r, g, b);
        }
    }

    private void OnSettingChanged(string key, string value)
    {
        if (key == "appearance.translucent" ||
            key == "appearance.translucent.background-opacity" ||
            key == "appearance.translucent.card-opacity")
        {
            ApplyMica();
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
