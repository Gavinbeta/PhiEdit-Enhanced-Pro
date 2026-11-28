using Microsoft.UI.Xaml;

namespace PhiEdit.App;

public partial class App : Application
{
    private Window? _window;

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
        _window = window;
        var arguments = args.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // 第一个既不是开关、也不是纯数字的参数视为谱面路径。
        var pathArgument = arguments.FirstOrDefault(item =>
            !item.StartsWith("--", StringComparison.Ordinal) &&
            !double.TryParse(item, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out _));
        window.Activate();

        // 带谱面路径或 --editor 参数时，在独立编辑器子窗口中打开（主界面保持可用）。
        var wantsEditor = arguments.Contains("--editor", StringComparer.OrdinalIgnoreCase);
        if (pathArgument is not null || wantsEditor)
        {
            var editor = MainWindow.OpenEditorWindow(pathArgument);
            var beatArgument = arguments.FirstOrDefault(item => double.TryParse(item,
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _));
            if (editor is not null && beatArgument is not null &&
                double.TryParse(beatArgument, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var beat))
            {
                editor.SetStartupBeat(beat);
            }
        }
        if (arguments.Contains("--preview") ||
            Environment.GetEnvironmentVariable("PHIEDIT_OPEN_PREVIEW") == "1")
        {
            window.OpenPreviewForStartup();
        }
    }
}
