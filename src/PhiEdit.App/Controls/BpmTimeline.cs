using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PhiEdit.Core.Bpm;
using System.Numerics;

namespace PhiEdit.App.Controls;

/// <summary>
/// BPM 计算器的可视化：把平滑声音能量曲线、检测到的瞬态与四分音符拍点网格画在同一条时间轴上。
/// 能量曲线为背景填充，瞬态为竖线，拍点网格为虚线，便于肉眼核对检测质量。
/// </summary>
public sealed class BpmTimeline : UserControl
{
    private readonly CanvasControl _canvas = new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
    };

    private double[] _energy = Array.Empty<double>();
    private double _frameSeconds;
    private IReadOnlyList<double> _transients = Array.Empty<double>();
    private IReadOnlyList<double> _beatGrid = Array.Empty<double>();
    private double _duration;

    public BpmTimeline()
    {
        Content = _canvas;
        _canvas.Draw += OnDraw;
        _canvas.SizeChanged += (_, _) => _canvas.Invalidate();
    }

    /// <summary>设置要显示的分析结果。halfTime 为真时显示半速读法的拍点网格。</summary>
    public void Show(BpmAnalysisResult result, bool halfTime = false)
    {
        _energy = result.EnergyCurve.ToArray();
        _frameSeconds = result.EnergyFrameSeconds;
        _transients = result.TransientPositions;
        _beatGrid = halfTime ? result.HalfTimeBeatGrid : result.BeatGrid;
        _duration = result.DurationSeconds;
        _canvas.Invalidate();
    }

    /// <summary>清空显示。</summary>
    public void Clear()
    {
        _energy = Array.Empty<double>();
        _transients = Array.Empty<double>();
        _beatGrid = Array.Empty<double>();
        _duration = 0;
        _canvas.Invalidate();
    }

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var drawing = args.DrawingSession;
        var width = _canvas.ActualWidth;
        var height = _canvas.ActualHeight;
        drawing.Clear(Windows.UI.Color.FromArgb(255, 22, 25, 30));
        if (width <= 1 || height <= 1 || _energy.Length == 0 || _duration <= 0)
        {
            return;
        }

        var left = 12f;
        var right = (float)Math.Max(left + 10, width - 12);
        var top = 14f;
        var bottom = (float)Math.Max(top + 10, height - 22);
        var plotWidth = right - left;
        var plotHeight = bottom - top;

        var curveColor = Windows.UI.Color.FromArgb(255, 72, 132, 214);
        var fillColor = Windows.UI.Color.FromArgb(110, 72, 132, 214);
        var transientColor = Windows.UI.Color.FromArgb(255, 255, 176, 74);
        var gridColor = Windows.UI.Color.FromArgb(150, 120, 200, 140);
        var axisColor = Windows.UI.Color.FromArgb(255, 150, 158, 170);

        // 拍点网格：每格一个四分音符。
        foreach (var beat in _beatGrid)
        {
            var x = left + (float)(beat / _duration) * plotWidth;
            drawing.DrawLine(x, top, x, bottom, gridColor, 1f);
        }

        // 能量曲线：按像素列取该列的最大值，避免上万点逐点绘制。
        var peak = 0.0;
        for (var i = 0; i < _energy.Length; i++)
        {
            if (_energy[i] > peak)
            {
                peak = _energy[i];
            }
        }

        if (peak > 0)
        {
            var columns = Math.Max(1, (int)plotWidth);
            var points = new Vector2[columns + 1];
            for (var column = 0; column <= columns; column++)
            {
                var from = (int)(column / (double)columns * _energy.Length);
                var to = (int)((column + 1) / (double)columns * _energy.Length);
                if (to <= from)
                {
                    to = Math.Min(_energy.Length, from + 1);
                }

                var value = 0.0;
                for (var i = from; i < to && i < _energy.Length; i++)
                {
                    if (_energy[i] > value)
                    {
                        value = _energy[i];
                    }
                }

                var x = left + column * (plotWidth / columns);
                var y = bottom - (float)(value / peak) * plotHeight;
                points[column] = new Vector2(x, y);
            }

            // 曲线下方填充，再描出曲线轮廓。
            for (var column = 1; column <= columns; column++)
            {
                drawing.DrawLine(points[column - 1], points[column], curveColor, 1.4f);
                drawing.DrawLine(points[column].X, points[column].Y, points[column].X, bottom, fillColor, 1f);
            }
        }

        // 瞬态标记。
        foreach (var transient in _transients)
        {
            var x = left + (float)(transient / _duration) * plotWidth;
            drawing.DrawLine(x, bottom - plotHeight * 0.35f, x, bottom, transientColor, 1.2f);
        }

        // 时间轴刻度。
        drawing.DrawLine(left, bottom, right, bottom, axisColor, 1f);
        var step = _duration > 120 ? 30 : _duration > 40 ? 10 : 5;
        for (var second = 0.0; second <= _duration; second += step)
        {
            var x = left + (float)(second / _duration) * plotWidth;
            drawing.DrawLine(x, bottom, x, bottom + 5, axisColor, 1f);
        }
    }
}
