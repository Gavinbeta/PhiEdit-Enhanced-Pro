using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace PhiEdit.App;

public partial class App : Application
{
    /// <summary>主界面窗口（唯一）。</summary>
    public static MainWindow? LandingWindow { get; set; }

    /// <summary>已打开的编辑器窗口，按规范化文件路径索引，防止同一文件重复打开。</summary>
    private static readonly Dictionary<string, EditorWindow> OpenEditors = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<EditorWindow> EditorsWithoutFile = new();

    public static string VersionText => "1.18.0_BETA15";

    public App()
    {
        InitializeComponent();
        RequestedTheme = ApplicationTheme.Dark;
        UnhandledException += (_, e) =>
        {
            try
            {
                var log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PhiEditEnhancedPro", "crash.log");
                Directory.CreateDirectory(Path.GetDirectoryName(log)!);
                File.AppendAllText(log, $"[{DateTime.Now}] {e.Exception}\n\n");
            }
            catch
            {
                // 忽略日志写入失败。
            }
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var window = new MainWindow();
        window.Activate();
    }

    /// <summary>
    /// 打开独立编辑器子窗口。同一谱面文件已打开时只激活已有窗口；
    /// chartPath 为空表示新建空白谱面。
    /// </summary>
    public static EditorWindow? OpenEditor(string? chartPath)
    {
        if (!string.IsNullOrWhiteSpace(chartPath))
        {
            var fullPath = Path.GetFullPath(chartPath);
            if (OpenEditors.TryGetValue(fullPath, out var existing))
            {
                existing.Activate();
                return existing;
            }
            var editor = new EditorWindow(fullPath);
            OpenEditors[fullPath] = editor;
            editor.Closed += (_, _) => OpenEditors.Remove(fullPath);
            editor.Activate();
            return editor;
        }

        var newEditor = new EditorWindow(null);
        EditorsWithoutFile.Add(newEditor);
        newEditor.Closed += (_, _) => EditorsWithoutFile.Remove(newEditor);
        newEditor.Activate();
        return newEditor;
    }

    /// <summary>指定路径是否已有打开的编辑器窗口。</summary>
    public static bool IsEditorOpen(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return OpenEditors.ContainsKey(fullPath);
    }

    /// <summary>目标路径是否未被其他编辑器占用。</summary>
    public static bool CanRegisterEditorPath(EditorWindow editor, string path)
    {
        var fullPath = Path.GetFullPath(path);
        return !OpenEditors.TryGetValue(fullPath, out var existing) || ReferenceEquals(existing, editor);
    }

    /// <summary>编辑器窗口保存为文件时登记路径；冲突时返回 false，不修改当前文件关联。</summary>
    public static bool RegisterEditorPath(EditorWindow editor, string path)
    {
        if (!CanRegisterEditorPath(editor, path))
        {
            return false;
        }

        var fullPath = Path.GetFullPath(path);
        EditorsWithoutFile.Remove(editor);
        OpenEditors[fullPath] = editor;
        return true;
    }

    public static void UnregisterEditor(string fullPath) => OpenEditors.Remove(fullPath);

    /// <summary>主界面皮肤库变更后同步到所有打开的编辑器窗口。</summary>
    public static void NotifySkinsChanged()
    {
        if (LandingWindow is null)
        {
            return;
        }
        foreach (var editor in OpenEditors.Values.Concat(EditorsWithoutFile))
        {
            editor.SyncSkinsFrom(LandingWindow.SharedSkins);
        }
    }

    /// <summary>主界面初始放置：居中大窗口。</summary>
    public static void ApplyInitialLandingPlacement(Window window)
    {
        try
        {
            var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
            var id = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(handle);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(id);
            var display = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(id,
                Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
            var work = display.WorkArea;
            var width = Math.Max(1024, (int)(work.Width * 0.86));
            var height = Math.Max(680, (int)(work.Height * 0.88));
            appWindow.Resize(new SizeInt32(width, height));
            appWindow.Move(new PointInt32(work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2));

            // 主界面最小尺寸，防止窗口过小时布局混乱。
            // 最小尺寸：宽度按开始页布局所需往上取整十数，高度按 16:9 适配。
            const int minWidth = 1580;
            const int minHeight = 889;
            appWindow.Changed += (sender, args) =>
            {
                if (!args.DidSizeChange)
                {
                    return;
                }
                var current = sender.Size;
                if (current.Width < minWidth || current.Height < minHeight)
                {
                    sender.Resize(new SizeInt32(
                        Math.Max(minWidth, current.Width),
                        Math.Max(minHeight, current.Height)));
                }
            };
        }
        catch
        {
            // 窗口初始化失败时保持默认位置，不影响使用。
        }
    }
}
