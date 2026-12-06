using Microsoft.UI.Xaml;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml.Media;

namespace PhiEdit.App.Services;

/// <summary>
/// WinUI 3 云母（Mica）背景接入：通过 Window.SystemBackdrop 设置，
/// 由 WinUI 内部处理 DispatcherQueue 与系统支持性。仅在 Windows 11 及支持的系统上生效。
/// 主界面专用；编辑器窗口不接入。
/// </summary>
public sealed class MicaHelper
{
    private readonly Window _window;
    private MicaBackdrop? _backdrop;

    public MicaHelper(Window window)
    {
        _window = window;
    }

    /// <summary>系统是否支持 Mica。</summary>
    public static bool IsSupported => MicaController.IsSupported();

    /// <summary>
    /// 应用或关闭 Mica。返回是否实际处于 Mica 状态。
    /// 不支持时静默回退纯色背景。
    /// </summary>
    public bool Apply(bool enable)
    {
        if (!enable || !IsSupported)
        {
            _window.SystemBackdrop = null;
            _backdrop = null;
            return false;
        }
        if (_backdrop is null)
        {
            _backdrop = new MicaBackdrop();
        }
        _window.SystemBackdrop = _backdrop;
        return true;
    }
}
