using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;

namespace PhiEdit.App.Services;

/// <summary>
/// WinUI 3 云母（Mica）背景接入：主界面专用，编辑器窗口不接入。
/// 通过 MicaController.TintColor 控制着色强度——Alpha 越低壁纸越透出，越高越接近纯色。
/// </summary>
public sealed class MicaHelper : IDisposable
{
    private readonly Window _window;
    private MicaController? _controller;
    private SystemBackdropConfiguration? _configuration;
    private ICompositionSupportsSystemBackdrop? _target;

    public MicaHelper(Window window)
    {
        _window = window;
    }

    /// <summary>系统是否支持 Mica。</summary>
    public static bool IsSupported => MicaController.IsSupported();

    /// <summary>应用 Mica 并设置着色。tint 的 Alpha 决定壁纸透出程度。</summary>
    public bool Apply(bool enable, Windows.UI.Color tint)
    {
        if (!enable || !IsSupported)
        {
            Clear();
            return false;
        }
        try
        {
            if (_controller is null)
            {
                _configuration = new SystemBackdropConfiguration { IsInputActive = true };
                _controller = new MicaController();
                _target = (ICompositionSupportsSystemBackdrop)_window;
                _controller.AddSystemBackdropTarget(_target);
            }
            _configuration!.Theme = SystemBackdropTheme.Dark;
            _controller.TintColor = tint;
            _controller.SetSystemBackdropConfiguration(_configuration);
            return true;
        }
        catch
        {
            Clear();
            return false;
        }
    }

    private void Clear()
    {
        if (_controller is not null)
        {
            try
            {
                if (_target is not null)
                {
                    _controller.RemoveSystemBackdropTarget(_target);
                }
                _controller.Dispose();
            }
            catch
            {
                // 忽略清理失败。
            }
            _controller = null;
            _configuration = null;
            _target = null;
        }
        _window.SystemBackdrop = null;
    }

    public void Dispose() => Clear();
}
