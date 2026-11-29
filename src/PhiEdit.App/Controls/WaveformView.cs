using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace PhiEdit.App.Controls;

/// <summary>
/// 音频波形视图：把预先计算好的振幅包络画在 CanvasControl 上。
/// 每行数据为一对 (min, max)，表示对应时间片内的振幅范围；
/// 控件尺寸变化时按新宽度/高度重新映射，波形随之缩放。
/// </summary>
public sealed class WaveformView : UserControl
{
    private readonly CanvasControl _canvas = new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
    };

    /// <summary>归一化的振幅包络，成对存放 (min, max)，范围 -1..1。</summary>
    private float[] _envelope = Array.Empty<float>();

    public WaveformView()
    {
        Content = _canvas;
        _canvas.Draw += OnDraw;
        // 尺寸变化时重绘，波形随控件大小自适应缩放。
        _canvas.SizeChanged += (_, _) => _canvas.Invalidate();
        // Win2D 资源在 Loaded 后才就绪，首次加载后主动重绘一次。
        _canvas.Loaded += (_, _) => _canvas.Invalidate();
        Loaded += (_, _) => _canvas.Invalidate();
    }

    /// <summary>设置波形包络；传入空数组表示清空。</summary>
    public void SetEnvelope(IReadOnlyList<float> envelope)
    {
        _envelope = envelope is null ? Array.Empty<float>() : envelope.ToArray();
        _canvas.Invalidate();
        // 布局完成后再重绘一次，避免首帧尺寸尚未确定时绘制被跳过。
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () => _canvas.Invalidate());
    }

    /// <summary>清空波形。</summary>
    public void Clear() => SetEnvelope(Array.Empty<float>());

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var drawing = args.DrawingSession;
        var width = sender.ActualWidth;
        var height = sender.ActualHeight;
        drawing.Clear(Microsoft.UI.Colors.Transparent);
        if (width <= 2 || height <= 2 || _envelope.Length < 2)
        {
            return;
        }

        var dark = ActualTheme == ElementTheme.Dark;
        var waveColor = dark ? Color.FromArgb(255, 76, 194, 255) : Color.FromArgb(255, 0, 103, 192);
        var centerColor = dark ? Color.FromArgb(90, 76, 194, 255) : Color.FromArgb(90, 0, 103, 192);

        var padding = 6f;
        var plotWidth = Math.Max(1f, (float)width - padding * 2);
        var plotHeight = Math.Max(1f, (float)height - padding * 2);
        var centerY = padding + plotHeight / 2f;

        // 中线：让静音段仍有可见的基准线。
        drawing.DrawLine(padding, centerY, padding + plotWidth, centerY, centerColor, 1f);

        var pairs = _envelope.Length / 2;
        var step = plotWidth / pairs;
        var lineWidth = Math.Max(1f, Math.Min(2f, step));
        for (var i = 0; i < pairs; i++)
        {
            var min = _envelope[i * 2];
            var max = _envelope[i * 2 + 1];
            var x = padding + i * step;
            var top = centerY - max * plotHeight / 2f;
            var bottom = centerY - min * plotHeight / 2f;
            if (bottom - top < 1f)
            {
                bottom = top + 1f;
            }
            drawing.DrawLine(x, top, x, bottom, waveColor, lineWidth);
        }
    }
}
