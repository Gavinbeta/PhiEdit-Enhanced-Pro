using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PhiEdit.App.Services;
using PhiEdit.Core.Beats;
using PhiEdit.Core.Charts;
using PhiEdit.Core.Editing;
using PhiEdit.Core.Layout;
using PhiEdit.Core.Rendering;
using PhiEdit.Core.Skins;
using System.Numerics;
using Windows.Foundation;

namespace PhiEdit.App.Controls;

/// <summary>
/// 唯一的编辑画布：一个 CanvasControl 同时绘制左侧音符区与右侧判定线区。
///
/// 两侧共用同一个 EditViewport、同一套网格参数与同一个选中状态；中间只保留一条
/// 窄槽用于分隔和拍号，不存在两块独立画布，因此不会出现双重网格线或滚动不同步。
/// </summary>
public sealed class EditorCanvas : UserControl
{
    private const double GutterWidth = 24;
    private const double HeaderHeight = 24;
    private const double FooterHeight = 26;
    private const double DragThreshold = 3;

    private readonly CanvasControl _canvas = new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
    };

    private EditorSession? _session;
    private ChartEditor? _editor;

    private double _splitRatio = 0.5;

    private Note? _dragNote;
    private LineEvent? _dragEvent;
    private double _pressX;
    private double _pressY;
    private bool _noteDragMoved;
    private bool _eventDragMoved;
    private double _notePointerBeat;
    private double _notePointerStageX;
    private double _eventPointerBeat;

    private readonly List<NoteDragOrigin> _noteOrigins = new();
    private readonly List<EventDragOrigin> _eventOrigins = new();

    private enum MarqueeArea { None, Notes, Events }

    private MarqueeArea _marqueeArea;
    private double _marqueeStartX;
    private double _marqueeStartY;
    private double _marqueeCurrentX;
    private double _marqueeCurrentY;
    private bool _marqueeAppend;

    private enum PendingPlacement { None, Hold, Event }

    private Point _lastPointerPosition;
    private PendingPlacement _pendingPlacement;
    private double _pendingStartBeat;
    private double _pendingStageX;
    private int _pendingChannel;

    private readonly record struct NoteDragOrigin(Note Note, double Beat, double End, double X);
    private readonly record struct EventDragOrigin(LineEvent Event, double Start, double End, double StartValue, double EndValue);

    public EditorCanvas()
    {
        Content = _canvas;
        _canvas.Draw += OnDraw;
        _canvas.CreateResources += (sender, _) => EnsureSkinLoaded(sender);
        _canvas.SizeChanged += (_, _) => Invalidate();
        _canvas.PointerPressed += OnPointerPressed;
        _canvas.PointerMoved += OnPointerMoved;
        _canvas.PointerReleased += OnPointerReleased;
        _canvas.PointerCanceled += OnPointerCanceled;
        _canvas.PointerCaptureLost += (_, _) => CancelDrag();
        _canvas.DoubleTapped += OnDoubleTapped;
        _canvas.IsTabStop = true;
    }

    public EditorPalette Palette { get; set; } = new();

    /// <summary>
    /// 透明背景模式：不绘制不透明底色，让下层的实时预览画布透出来。
    /// 网格、音符、事件与播放头的绘制保持不变。默认关闭，保持独立使用场景的外观。
    /// </summary>
    public bool TransparentBackground { get; set; }

    /// <summary>透明模式下的底色不透明度（0 = 完全透出下层预览，1 = 不透明）。预留给后续调节。</summary>
    public double BackgroundOpacity { get; set; } = 0.12;

    /// <summary>工作区布局：决定左右栏绘制音符/事件/噪域/音乐。</summary>
    public WorkspaceLayout? Workspace { get; set; }

    /// <summary>是否绘制横向时间网格线。</summary>
    public bool ShowHorizontalGrid { get; set; } = true;

    /// <summary>是否绘制纵向拍网格线。</summary>
    public bool ShowVerticalGrid { get; set; } = true;

    public NoteSkinRenderer? Renderer { get; set; }

    public double NoteSize { get; set; } = 200;

    public ICanvasResourceCreator CanvasResourceCreator => _canvas;

    public IReadOnlyList<EventTrackKind> Tracks { get; set; } = EventTrackKinds.Standard;

    /// <summary>特殊层显示扩展轨道，基础层显示五条标准轨道。</summary>
    private IReadOnlyList<EventTrackKind> ActiveTracks =>
        _session?.CurrentLayer == JudgeLine.SpecialLayer ? EventTrackKinds.Extended : Tracks;

    public event EventHandler<string>? SkinLoadFailed;

    public event EventHandler? SelectionChanged;

    public EditorSession? Session
    {
        get => _session;
        set
        {
            if (_session is not null)
            {
                _session.Viewport.ViewChanged -= OnViewChanged;
            }

            _session = value;

            if (_session is not null)
            {
                _session.Viewport.ViewChanged += OnViewChanged;
            }

            Invalidate();
        }
    }

    public ChartEditor? Editor
    {
        get => _editor;
        set => _editor = value;
    }

    /// <summary>左右半区分割位置（0–1），由主窗口的可拖动分隔条更新。</summary>
    public double SplitRatio
    {
        get => _splitRatio;
        set
        {
            _splitRatio = Math.Clamp(value, 0.15, 0.85);
            Invalidate();
        }
    }

    private void OnViewChanged(object? sender, EventArgs e) => Invalidate();

    public void Invalidate() => _canvas.Invalidate();

    private bool _skinLoading;
    private bool _skinReloadPending;

    public void RequestSkinReload()
    {
        _skinReloadPending = true;
        Invalidate();
    }

    private void EnsureSkinLoaded(ICanvasResourceCreator creator)
    {
        var skin = _session?.Skins.Active;
        var renderer = Renderer;
        if (skin is null || renderer is null || _skinLoading)
        {
            return;
        }

        if (!_skinReloadPending && renderer.IsReady && renderer.Skin?.Id == skin.Id)
        {
            return;
        }

        _skinReloadPending = false;
        _skinLoading = true;
        _ = LoadSkinAsync(creator, skin, renderer);
    }

    private async Task LoadSkinAsync(ICanvasResourceCreator creator, NoteSkin skin, NoteSkinRenderer renderer)
    {
        try
        {
            await renderer.ApplyAsync(creator, skin);
            Invalidate();
        }
        catch (Exception exception)
        {
            SkinLoadFailed?.Invoke(this, $"皮肤加载失败：{exception.Message}");
        }
        finally
        {
            _skinLoading = false;
        }
    }

    private (double Split, double LeftWidth, double RightLeft, double RightWidth) Layout(double width)
    {
        var split = width * _splitRatio;
        var leftWidth = Math.Max(80, split - GutterWidth / 2);
        var rightLeft = Math.Min(width - 80, split + GutterWidth / 2);
        return (split, leftWidth, rightLeft, Math.Max(80, width - rightLeft));
    }

    private (WorkspaceContent Content, double Left, double Width) RegionAt(double x, double width)
    {
        var workspace = Workspace ?? new WorkspaceLayout();
        var layout = Layout(width);
        if (!workspace.IsDual)
        {
            return (workspace.Single, 0, width);
        }

        return x <= layout.LeftWidth
            ? (workspace.Left, 0, layout.LeftWidth)
            : (workspace.Right, layout.RightLeft, layout.RightWidth);
    }

    private (WorkspaceContent Content, double Left, double Width) RegionFor(WorkspaceContent content, double width)
    {
        var workspace = Workspace ?? new WorkspaceLayout();
        var layout = Layout(width);
        if (!workspace.IsDual)
        {
            return (workspace.Single, 0, width);
        }

        return content == workspace.Left
            ? (content, 0, layout.LeftWidth)
            : (content, layout.RightLeft, layout.RightWidth);
    }

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var session = _session;
        var drawing = args.DrawingSession;
        // 透明模式下用全透明清屏，让下层实时预览画布透出；底色以半透明矩形叠加。
        drawing.Clear(TransparentBackground
            ? Windows.UI.Color.FromArgb(0, 0, 0, 0)
            : Palette.Surface.ToWinColor());

        var width = _canvas.ActualWidth;
        var height = _canvas.ActualHeight;
        if (session is null || width <= 0 || height <= 0)
        {
            return;
        }

        EnsureSkinLoaded(sender);

        var viewport = session.Viewport;
        viewport.ViewportHeight = height;

        var layout = Layout(width);

        // 两侧底色一致，中间不再画灰色区域，视觉上是一块连续画布。
        // 透明模式下降低底色不透明度，让后方预览透出，同时保留网格的可读性。
        if (TransparentBackground)
        {
            var surface = Palette.Surface;
            var alpha = (byte)Math.Round(Math.Clamp(BackgroundOpacity, 0, 1) * 255);
            drawing.FillRectangle(new Rect(0, 0, (float)width, (float)height),
                Windows.UI.Color.FromArgb(alpha, surface.R, surface.G, surface.B));
        }
        else
        {
            drawing.FillRectangle(new Rect(0, 0, (float)width, (float)height), Palette.Surface.ToWinColor());
        }

        var playheadY = viewport.PlayheadY;
        var workspace = Workspace ?? new WorkspaceLayout();
        var noteRegion = RegionFor(WorkspaceContent.Notes, width);
        viewport.NoteWidth = Math.Max(80, noteRegion.Width - Palette.GridInsetX * 2);

        if (workspace.IsDual)
        {
            DrawRegion(drawing, session, viewport, workspace.Left, 0, layout.LeftWidth, height, playheadY,
                layout.LeftWidth + GutterWidth / 2, session.GridCount);
            DrawRegion(drawing, session, viewport, workspace.Right, layout.RightLeft, layout.RightWidth, height, playheadY,
                width - 14, 6);
            DrawPlayhead(drawing, 0, layout.LeftWidth, playheadY);
            DrawPlayhead(drawing, layout.RightLeft, layout.RightWidth, playheadY);
        }
        else
        {
            DrawRegion(drawing, session, viewport, workspace.Single, 0, width, height, playheadY,
                width - 14, session.GridCount);
            DrawPlayhead(drawing, 0, width, playheadY);
        }
        DrawMarquee(drawing);
    }

    /// <summary>
    /// 按工作区内容绘制一个栏位。网格必须跟随栏位内容——音符区画竖线网格，
    /// 事件区只画横向时间网格，音乐/预览区不画网格（预览区由下方独立画布呈现）。
    /// </summary>
    private void DrawRegion(CanvasDrawingSession drawing, EditorSession session, EditViewport viewport,
        WorkspaceContent content, double left, double regionWidth, double height, double playheadY,
        double gridLabelRight, int gridCount)
    {
        switch (content)
        {
            case WorkspaceContent.Preview:
                // 预览栏位：画全黑底，真实预览由叠在上层的 WorkspacePreview 画布呈现。
                drawing.FillRectangle(new Rect(left, 0, regionWidth, height),
                    Windows.UI.Color.FromArgb(255, 0, 0, 0));
                break;
            case WorkspaceContent.Music:
                DrawMusicLayers(drawing, session, left, regionWidth, height);
                break;
            case WorkspaceContent.Events:
                if (ShowHorizontalGrid)
                {
                    DrawTimeGrid(drawing, session, viewport, left, regionWidth, playheadY, gridLabelRight);
                }
                DrawEvents(drawing, session, viewport, left, regionWidth, height);
                DrawPendingEvent(drawing, session, viewport, left, regionWidth, height);
                DrawHeader(drawing, left, regionWidth);
                DrawEventValues(drawing, session, left, regionWidth, playheadY);
                break;
            default: // Notes
                if (ShowHorizontalGrid)
                {
                    DrawTimeGrid(drawing, session, viewport, left, regionWidth, playheadY, gridLabelRight);
                }
                if (ShowVerticalGrid)
                {
                    DrawVerticalGrid(drawing, gridCount, left, regionWidth, playheadY);
                }
                DrawNotes(drawing, session, viewport, left, regionWidth, height);
                DrawPendingHold(drawing, session, viewport, left, regionWidth, height);
                break;
        }
    }

    /// <summary>音乐区：列出独立音乐层的指派与静音状态（与音符层/事件层无关）。</summary>
    private void DrawMusicLayers(CanvasDrawingSession drawing, EditorSession session,
        double left, double regionWidth, double height)
    {
        var layers = session.Document.MusicLayers;
        var x = (float)(left + Palette.GridInsetX);
        for (var index = 0; index < layers.Count; index++)
        {
            var layer = layers[index];
            var y = 24f + index * 28f;
            if (y > height - 8)
            {
                break;
            }
            var name = string.IsNullOrWhiteSpace(layer.Name) ? $"音乐 {index}" : layer.Name;
            var music = index == 0
                ? "主音乐"
                : layer.MusicIndex.HasValue ? $"其他音乐 {layer.MusicIndex.Value + 1}" : "未指派";
            var flags = (layer.MuteMusic ? " 音乐静音" : string.Empty) +
                        (layer.MuteHitSound ? " 音效静音" : string.Empty);
            var color = layer.MuteMusic ? Palette.BeatLabel : Palette.EventHeaderText;
            var textFormat = CanvasExtensions.TextFormat(13f);
            drawing.DrawText($"{name}：{music}{flags}", new Vector2(x, y), color.ToWinColor(), textFormat);
        }
    }

    private void DrawVerticalGrid(CanvasDrawingSession drawing, int count,
        double left, double width, double playheadY)
    {
        var grid = new VerticalGrid(count);
        var gridTop = (float)Palette.GridInsetTop;
        // 竖线一直画到判定线；灰线会盖住它压在判定线上的部分。
        var gridBottom = (float)Math.Max(gridTop, playheadY);
        var gridLeft = left + Palette.GridInsetX;
        var gridRight = left + width - Palette.GridInsetX;
        var span = Math.Max(1, gridRight - gridLeft);
        foreach (var stageX in grid.Lines())
        {
            var x = (float)(gridLeft + (stageX + VerticalGrid.StageHalfWidth) / VerticalGrid.StageWidth * span);
            if (x < gridLeft - 2 || x > gridRight + 2)
            {
                continue;
            }

            var center = Math.Abs(stageX) < 1e-6;
            var strokeWidth = center && grid.HasCenterLine ? Palette.VerticalCenterWidth : Palette.VerticalWidth;
            drawing.DrawLine(x, gridTop, x, gridBottom,
                EditorPalette.WithAlpha(Palette.VerticalLine, Palette.VerticalAlpha).ToWinColor(), strokeWidth);
        }
    }

    private void DrawTimeGrid(CanvasDrawingSession drawing, EditorSession session, EditViewport viewport,
        double left, double width, double playheadY, double labelX)
    {
        var gridLeft = (float)(left + Palette.GridInsetX);
        var gridRight = (float)Math.Max(gridLeft + 1, left + width - Palette.GridInsetX);
        var gridTop = Palette.GridInsetTop;
        var gridBottom = Math.Max(gridTop, playheadY - Palette.GridInsetBottom);
        var format = CanvasExtensions.TextFormat(22f, center: true, bold: true);

        foreach (var tick in GridLayout.Ticks(viewport.BottomBeat - 1, viewport.TopBeat + 1, session.Division))
        {
            if (tick.Beat < 0)
            {
                continue;
            }

            var y = viewport.YAtBeat(tick.Beat);
            if (y < gridTop - 4 || y > gridBottom + 4)
            {
                continue;
            }

            switch (tick.Kind)
            {
                case GridTickKind.Beat:
                    drawing.DrawLine(gridLeft, (float)y, gridRight, (float)y, Palette.BeatLine.ToWinColor(), Palette.BeatLineWidth);
                    drawing.DrawText(tick.Beat.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
                        new Vector2((float)labelX, (float)(y - 12)), Palette.BeatLabel.ToWinColor(), format);
                    break;
                case GridTickKind.Subdivision:
                    drawing.DrawLine(gridLeft, (float)y, gridRight, (float)y,
                        EditorPalette.WithAlpha(Palette.Subdivision, Palette.SubdivisionAlpha).ToWinColor(),
                        Palette.SubdivisionWidth);
                    break;
                default:
                    drawing.DrawLine(gridLeft, (float)y, gridRight, (float)y,
                        EditorPalette.WithAlpha(Palette.MinorSubdivision, Palette.MinorSubdivisionAlpha).ToWinColor(),
                        Palette.MinorSubdivisionWidth);
                    break;
            }
        }
    }

    private double ChannelWidth(double width) =>
        Math.Max(1, width - Palette.GridInsetX * 2) / Math.Max(1, ActiveTracks.Count);

    private void DrawHeader(CanvasDrawingSession drawing, double left, double width)
    {
        var gridLeft = (float)(left + Palette.GridInsetX);
        var gridWidth = (float)Math.Max(1, width - Palette.GridInsetX * 2);
        drawing.FillRectangle(new Rect(gridLeft, 0, gridWidth, (float)HeaderHeight),
            Palette.EventHeaderBackground.ToWinColor());
        var format = CanvasExtensions.TextFormat(16f, bold: true);
        var channelWidth = ChannelWidth(width);
        for (var channel = 0; channel < ActiveTracks.Count; channel++)
        {
            drawing.DrawText(ActiveTracks[channel].DisplayName(),
                new Vector2(gridLeft + (float)(channel * channelWidth + 6), 4),
                Palette.EventHeaderText.ToWinColor(), format);
        }
    }

    /// <summary>判定线数值：只显示数字，绿色粗体，中心压在灰线上，绘制在事件条上层。</summary>
    private void DrawEventValues(CanvasDrawingSession drawing, EditorSession session,
        double left, double width, double playheadY)
    {
        var line = session.CurrentLine;
        var beat = session.Viewport.Position;
        var gridLeft = left + Palette.GridInsetX;
        var channelWidth = ChannelWidth(width);
        var format = CanvasExtensions.TextFormat(24f, center: true, bold: true);
        var valueColor = Windows.UI.Color.FromArgb(255, 60, 230, 90);

        for (var channel = 0; channel < ActiveTracks.Count; channel++)
        {
            var kind = ActiveTracks[channel];
            var value = line is null ? 0 : CurrentValue(line, kind, session.CurrentLayer, beat);
            drawing.DrawText(value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
                new Vector2((float)(gridLeft + channel * channelWidth + channelWidth / 2),
                    (float)(playheadY - 15)), valueColor, format);
        }
    }

    private static double CurrentValue(JudgeLine line, EventTrackKind kind, int layer, double beat)
    {
        double? value = null;
        foreach (var item in line.Track(kind, layer))
        {
            if (beat >= item.StartBeat.Value && beat <= item.EndBeat.Value && item.DurationBeats > 1e-9)
            {
                var progress = (beat - item.StartBeat.Value) / item.DurationBeats;
                var eased = PhiEdit.Core.Easing.Easing.Evaluate(progress, item.Easing, item.EasingLeft, item.EasingRight);
                return item.StartValue + (item.EndValue - item.StartValue) * eased;
            }

            if (item.EndBeat.Value <= beat + 1e-9)
            {
                value = item.EndValue;
            }
        }

        return value ?? (kind == EventTrackKind.Alpha ? 255 : kind == EventTrackKind.Speed ? 1 : 0);
    }

    private void DrawPlayhead(CanvasDrawingSession drawing, double left, double width, double playheadY)
    {
        var gridLeft = (float)(left + Palette.GridInsetX);
        var gridRight = (float)Math.Max(gridLeft + 1, left + width - Palette.GridInsetX);
        drawing.DrawLine(gridLeft, (float)playheadY, gridRight, (float)playheadY,
            EditorPalette.WithAlpha(Palette.Judgement, Palette.JudgementAlpha).ToWinColor(), Palette.JudgementWidth);
    }

    private void DrawMarquee(CanvasDrawingSession drawing)
    {
        if (_marqueeArea == MarqueeArea.None)
        {
            return;
        }

        var rect = new Rect(Math.Min(_marqueeStartX, _marqueeCurrentX), Math.Min(_marqueeStartY, _marqueeCurrentY),
            Math.Abs(_marqueeCurrentX - _marqueeStartX), Math.Abs(_marqueeCurrentY - _marqueeStartY));
        drawing.FillRectangle(rect, EditorPalette.WithAlpha(Palette.MarqueeFill, 40).ToWinColor());
        drawing.DrawRectangle(rect, Palette.MarqueeStroke.ToWinColor(), 1f);
    }

    private double NoteScale(double paneWidth) => NoteSize * paneWidth / 1350.0;

    private static double BaseWidth(double scale, Note note) => scale * Math.Abs(note.Size);

    private void DrawNotes(CanvasDrawingSession drawing, EditorSession session, EditViewport viewport,
        double left, double width, double height)
    {
        var line = session.CurrentLine;
        if (line is null)
        {
            return;
        }

        var renderer = Renderer;
        var skin = renderer?.Skin;
        var textured = renderer is not null && renderer.IsReady && skin is not null;
        var scale = NoteScale(width);
        var simultaneous = session.Document.SimultaneousNotes();

        foreach (var note in line.Notes)
        {
            if (!session.Document.IsLayerVisible(note.Layer))
            {
                continue;
            }
            var y = viewport.YAtBeat(note.StartBeat.Value);
            var endY = viewport.YAtBeat(note.EndBeat.Value);
            if (Math.Max(y, endY) < -60 || Math.Min(y, endY) > height + 60)
            {
                continue;
            }

            var x = (float)(left + Palette.GridInsetX + viewport.StageXToPixel(note.PositionX));
            var selected = session.SelectedNotes.Contains(note);
            var highlighted = simultaneous.Contains(note);
            var alpha = (note.IsFake ? 0.45f : 1f) * (float)(Math.Clamp(note.Alpha, 0, 255) / 255);

            if (textured && renderer is not null && skin is not null &&
                DrawTextured(drawing, renderer, skin, note, x, y, endY, scale, highlighted, alpha, selected))
            {
                // 贴图已直接染绿，不再叠加绿色描边；描边只用于无贴图的回退绘制。
                continue;
            }

            var color = Palette.NoteColor(note.Type).ToWinColor();
            var plainWidth = (float)BaseWidth(scale, note);
            var plainHeight = 8f * (float)scale;
            if (note.Type == NoteType.Hold && Math.Abs(endY - y) > 0.5)
            {
                var top = (float)Math.Min(y, endY);
                var bodyHeight = (float)Math.Abs(endY - y);
                drawing.FillRoundedRectangle(new Rect(x - plainWidth / 2, top, plainWidth, bodyHeight), 4, 4,
                    EditorPalette.WithAlpha(Palette.NoteHold, 110).ToWinColor());
                drawing.DrawRoundedRectangle(new Rect(x - plainWidth / 2, top, plainWidth, bodyHeight), 4, 4, color, 1.5f);
            }

            var headY = (float)y - plainHeight / 2;
            drawing.FillRoundedRectangle(new Rect(x - plainWidth / 2, headY, plainWidth, plainHeight), 4, 4, color);
            if (selected)
            {
                var bounds = new Rect(x - plainWidth / 2 - 3, headY - 3, plainWidth + 6, plainHeight + 6);
                drawing.FillRectangle(bounds, EditorPalette.WithAlpha(Palette.SelectionFill, 90).ToWinColor());
                drawing.DrawRectangle(bounds, Palette.Selection.ToWinColor(), 2f);
            }
        }
    }

    private static bool DrawTextured(CanvasDrawingSession drawing, NoteSkinRenderer renderer, NoteSkin skin,
        Note note, float x, double y, double endY, double scale, bool highlighted, float opacity, bool selected)
    {
        var baseWidth = BaseWidth(scale, note);
        var noteWidth = baseWidth * (highlighted ? skin.HighlightScale : 1);

        if (note.Type == NoteType.Hold)
        {
            return DrawHoldTextured(drawing, renderer, skin, x, y, endY, noteWidth, highlighted, opacity, selected);
        }

        var name = note.Type switch
        {
            NoteType.Drag => highlighted ? "drag_mh.png" : "drag.png",
            NoteType.Flick => highlighted ? "flick_mh.png" : "flick.png",
            _ => highlighted ? "click_mh.png" : "click.png",
        };

        var bitmap = renderer[name];
        if (bitmap is null)
        {
            return false;
        }

        var height = noteWidth * bitmap.Size.Height / Math.Max(1, bitmap.Size.Width);
        DrawNoteImage(drawing, bitmap,
            new Rect(x - (float)noteWidth / 2, (float)y - (float)height / 2, (float)noteWidth, (float)height),
            new Rect(0, 0, bitmap.Size.Width, bitmap.Size.Height), opacity, selected);
        return true;
    }

    /// <summary>把贴图直接染成绿色；ColorMatrix 保留原图 alpha，形状不变。</summary>
    private static void DrawNoteImage(CanvasDrawingSession drawing, Microsoft.Graphics.Canvas.CanvasBitmap bitmap,
        Rect destination, Rect source, float opacity, bool selected)
    {
        if (!selected)
        {
            drawing.DrawImage(bitmap, destination, source, opacity);
            return;
        }

        var matrix = new Matrix5x4
        {
            M11 = 0, M12 = 0, M13 = 0, M14 = 0,
            M21 = 0, M22 = 0, M23 = 0, M24 = 0,
            M31 = 0, M32 = 0, M33 = 0, M34 = 0,
            M41 = 0, M42 = 0, M43 = 0, M44 = 1,
            M51 = 0, M52 = 1, M53 = 0.15f, M54 = 0,
        };
        var effect = new ColorMatrixEffect { Source = bitmap, ColorMatrix = matrix };
        drawing.DrawImage(effect, destination, source, opacity);
    }

    private static bool DrawHoldTextured(CanvasDrawingSession drawing, NoteSkinRenderer renderer, NoteSkin skin,
        float x, double y, double endY, double noteWidth, bool highlighted, float opacity, bool selected)
    {
        var bitmap = renderer[highlighted ? "hold_mh.png" : "hold.png"];
        if (bitmap is null)
        {
            return false;
        }

        var atlas = highlighted ? skin.Info.HoldAtlasMH : skin.Info.HoldAtlas;
        var tailPixels = atlas[0];
        var headPixels = atlas[1];
        var imageHeight = bitmap.Size.Height;
        var bodyPixels = imageHeight - tailPixels - headPixels;
        if (bodyPixels <= 0)
        {
            return false;
        }

        var headY = Math.Max(y, endY);
        var tailY = Math.Min(y, endY);
        var geometryBitmap = highlighted ? renderer["hold.png"] ?? bitmap : bitmap;
        var geometryAtlas = skin.Info.HoldAtlas;
        var textureScale = noteWidth / Math.Max(1, geometryBitmap.Size.Width);
        var headHeight = geometryAtlas[1] * textureScale;
        var tailHeight = geometryAtlas[0] * textureScale;
        var half = (float)noteWidth / 2;

        var bodyTop = tailY + tailHeight;
        var bodyBottom = headY - headHeight;
        if (bodyBottom > bodyTop)
        {
            DrawNoteImage(drawing, bitmap,
                new Rect(x - half, (float)bodyTop, (float)noteWidth, (float)(bodyBottom - bodyTop)),
                new Rect(0, tailPixels, bitmap.Size.Width, bodyPixels), opacity, selected);
        }

        DrawNoteImage(drawing, bitmap,
            new Rect(x - half, (float)(headY - headHeight), (float)noteWidth, (float)headHeight),
            new Rect(0, imageHeight - headPixels, bitmap.Size.Width, headPixels), opacity, selected);

        if (tailHeight > 0)
        {
            DrawNoteImage(drawing, bitmap,
                new Rect(x - half, (float)tailY, (float)noteWidth, (float)tailHeight),
                new Rect(0, 0, bitmap.Size.Width, tailPixels), opacity, selected);
        }

        return true;
    }

    private void DrawEvents(CanvasDrawingSession drawing, EditorSession session, EditViewport viewport,
        double left, double width, double height)
    {
        var line = session.CurrentLine;
        if (line is null)
        {
            return;
        }

        var channelWidth = ChannelWidth(width);
        var barWidth = Math.Max(6, channelWidth * 0.62);
        var gridLeft = left + Palette.GridInsetX;

        for (var channel = 0; channel < ActiveTracks.Count; channel++)
        {
            var kind = ActiveTracks[channel];
            var events = line.Track(kind, session.CurrentLayer);
            if (events.Count == 0)
            {
                continue;
            }

            var barX = (float)(gridLeft + channel * channelWidth + (channelWidth - barWidth) / 2);
            var visible = events.Where(item =>
            {
                var top = viewport.YAtBeat(item.EndBeat.Value);
                var bottom = viewport.YAtBeat(item.StartBeat.Value);
                return bottom >= -10 && top <= height + 10;
            }).ToList();
            var values = visible.SelectMany(item => new[] { item.StartValue, item.EndValue }).ToList();
            var rangeMin = values.Count > 0 ? values.Min() : 0;
            var rangeMax = values.Count > 0 ? values.Max() : 1;
            if (Math.Abs(rangeMax - rangeMin) < 1e-9)
            {
                rangeMin -= 1;
                rangeMax += 1;
            }

            foreach (var item in visible)
            {
                var top = viewport.YAtBeat(item.EndBeat.Value);
                var bottom = viewport.YAtBeat(item.StartBeat.Value);
                var rectTop = (float)Math.Max(0, top);
                var rectBottom = (float)Math.Min(height, bottom);
                var rectHeight = Math.Max(2f, rectBottom - rectTop);
                var selected = session.SelectedEvents.Contains(item);
                var fillTop = selected
                    ? Windows.UI.Color.FromArgb(220, 76, 232, 108)
                    : Windows.UI.Color.FromArgb(210, 112, 231, 226);
                var fillBottom = selected
                    ? Windows.UI.Color.FromArgb(220, 24, 196, 72)
                    : Windows.UI.Color.FromArgb(210, 236, 182, 218);
                using var gradient = new CanvasLinearGradientBrush(drawing, fillTop, fillBottom)
                {
                    StartPoint = new Vector2((float)(barX + barWidth / 2), rectTop),
                    EndPoint = new Vector2((float)(barX + barWidth / 2), rectBottom),
                };
                drawing.FillRectangle(new Rect(barX, rectTop, (float)barWidth, rectHeight), gradient);

                // 事件条中央白线与加粗的橙色缓动曲线。
                var centerX = barX + (float)barWidth / 2;
                drawing.DrawLine(centerX, rectTop, centerX, rectBottom,
                    Windows.UI.Color.FromArgb(190, 255, 255, 255), 1f);
                DrawEasingCurve(drawing, item, barX, (float)barWidth, rectTop, rectBottom, rangeMin, rangeMax);
            }
        }
    }

    private void DrawEasingCurve(CanvasDrawingSession drawing, LineEvent item, float barX, float barWidth,
        float top, float bottom, double rangeMin, double rangeMax)
    {
        if (item.DurationBeats <= 1e-9 || bottom - top <= 2f)
        {
            return;
        }

        const int steps = 36;
        const float padding = 4f;
        var usableWidth = Math.Max(1f, barWidth - padding * 2);
        var color = EditorPalette.WithAlpha(Palette.EventCurve, 240).ToWinColor();
        Vector2? previous = null;

        for (var step = 0; step <= steps; step++)
        {
            var progress = step / (double)steps;
            var eased = PhiEdit.Core.Easing.Easing.Evaluate(progress, item.Easing, item.EasingLeft, item.EasingRight);
            var value = item.StartValue + (item.EndValue - item.StartValue) * eased;
            var normalized = Math.Clamp((value - rangeMin) / (rangeMax - rangeMin), 0, 1);
            var point = new Vector2(barX + padding + (float)normalized * usableWidth,
                bottom - (float)progress * (bottom - top));
            if (previous is Vector2 last)
            {
                drawing.DrawLine(last, point, color, Palette.BeatLineWidth);
            }

            previous = point;
        }
    }

    // ---------------------------------------------------------------- 交互

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_session is null)
        {
            return;
        }

        var point = e.GetCurrentPoint(_canvas).Position;
        _lastPointerPosition = point;
        _pressX = point.X;
        _pressY = point.Y;

        var region = RegionAt(point.X, _canvas.ActualWidth);
        switch (region.Content)
        {
            case WorkspaceContent.Notes:
                BeginNoteInteraction(point, e, region.Left, region.Width);
                break;
            case WorkspaceContent.Events:
                BeginEventInteraction(point, e, region.Left, region.Width);
                break;
        }

        e.Handled = true;
    }

    private void BeginNoteInteraction(Point point, PointerRoutedEventArgs e, double left, double width)
    {
        if (_session is null)
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Shift);
        var hit = HitTestNote(point.X - left, point.Y, width);

        if (hit is not null)
        {
            if (ctrl)
            {
                _session.SelectedEvents.Clear();
                if (!_session.SelectedNotes.Remove(hit))
                {
                    _session.SelectedNotes.Add(hit);
                }
                RaiseSelectionChanged();
                return;
            }

            if (_session.SelectedNotes.Contains(hit))
            {
                _session.SelectedEvents.Clear();
            }
            else
            {
                _session.SelectNote(hit);
            }

            RaiseSelectionChanged();
            _dragNote = hit;
            _noteDragMoved = false;
            CaptureNoteOrigins();
            _notePointerBeat = SnapBeat(_session.Viewport.BeatAtY(point.Y));
            _notePointerStageX = SnapX(_session.Viewport.PixelToStageX(
                ClampNotePixel(point.X - left, width) - Palette.GridInsetX));
            _canvas.CapturePointer(e.Pointer);
            return;
        }

        _marqueeArea = MarqueeArea.Notes;
        _marqueeAppend = shift;
        _marqueeStartX = _marqueeCurrentX = point.X;
        _marqueeStartY = _marqueeCurrentY = point.Y;
        if (!shift)
        {
            _session.SelectedNotes.Clear();
            _session.SelectedEvents.Clear();
            RaiseSelectionChanged();
        }

        _canvas.CapturePointer(e.Pointer);
    }

    private void BeginEventInteraction(Point point, PointerRoutedEventArgs e, double left, double width)
    {
        if (_session is null)
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Shift);
        var hit = HitTestEvent(point.X - left, point.Y, width);

        if (hit is not null)
        {
            if (ctrl)
            {
                _session.SelectedNotes.Clear();
                if (!_session.SelectedEvents.Remove(hit))
                {
                    _session.SelectedEvents.Add(hit);
                }
                RaiseSelectionChanged();
                return;
            }

            if (_session.SelectedEvents.Contains(hit))
            {
                _session.SelectedNotes.Clear();
            }
            else
            {
                _session.SelectEvent(hit);
            }

            RaiseSelectionChanged();
            _dragEvent = hit;
            _eventDragMoved = false;
            CaptureEventOrigins();
            _eventPointerBeat = SnapBeat(_session.Viewport.BeatAtY(point.Y));
            _canvas.CapturePointer(e.Pointer);
            return;
        }

        _marqueeArea = MarqueeArea.Events;
        _marqueeAppend = shift;
        _marqueeStartX = _marqueeCurrentX = point.X;
        _marqueeStartY = _marqueeCurrentY = point.Y;
        if (!shift)
        {
            _session.SelectedEvents.Clear();
            _session.SelectedNotes.Clear();
            RaiseSelectionChanged();
        }

        _canvas.CapturePointer(e.Pointer);
    }

    private void CaptureNoteOrigins()
    {
        _noteOrigins.Clear();
        foreach (var note in _session!.SelectedNotes)
        {
            _noteOrigins.Add(new NoteDragOrigin(note, note.StartBeat.Value, note.EndBeat.Value, note.PositionX));
        }
    }

    private void CaptureEventOrigins()
    {
        _eventOrigins.Clear();
        foreach (var item in _session!.SelectedEvents)
        {
            _eventOrigins.Add(new EventDragOrigin(item, item.StartBeat.Value, item.EndBeat.Value,
                item.StartValue, item.EndValue));
        }
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_session is null)
        {
            return;
        }

        var point = e.GetCurrentPoint(_canvas);
        _lastPointerPosition = point.Position;
        if (_pendingPlacement != PendingPlacement.None)
        {
            Invalidate();
        }

        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        var position = point.Position;
        if (_marqueeArea != MarqueeArea.None)
        {
            _marqueeCurrentX = position.X;
            _marqueeCurrentY = position.Y;
            Invalidate();
            e.Handled = true;
            return;
        }

        var viewport = _session.Viewport;
        var beat = SnapBeat(viewport.BeatAtY(position.Y));
        var noteRegion = RegionFor(WorkspaceContent.Notes, _canvas.ActualWidth);

        if (_dragNote is not null)
        {
            if (!_noteDragMoved && Math.Abs(position.X - _pressX) < DragThreshold &&
                Math.Abs(position.Y - _pressY) < DragThreshold)
            {
                return;
            }

            // 以按下点为起点计算位移，保持鼠标与物件的相对位置不变。
            var clampedX = ClampNotePixel(position.X - noteRegion.Left, noteRegion.Width);
            var stageX = SnapX(viewport.PixelToStageX(clampedX - Palette.GridInsetX));
            var deltaBeat = beat - _notePointerBeat;
            var deltaX = stageX - _notePointerStageX;
            foreach (var state in _noteOrigins)
            {
                var start = Math.Max(0, state.Beat + deltaBeat);
                var duration = state.End - state.Beat;
                state.Note.StartBeat = Beat.FromValue(start);
                state.Note.EndBeat = Beat.FromValue(start + duration);
                state.Note.PositionX = Math.Clamp(state.X + deltaX,
                    -VerticalGrid.StageHalfWidth, VerticalGrid.StageHalfWidth);
            }

            _noteDragMoved = true;
            Invalidate();
            e.Handled = true;
            return;
        }

        if (_dragEvent is not null)
        {
            if (!_eventDragMoved && Math.Abs(position.X - _pressX) < DragThreshold &&
                Math.Abs(position.Y - _pressY) < DragThreshold)
            {
                return;
            }

            var delta = beat - _eventPointerBeat;
            foreach (var state in _eventOrigins)
            {
                var start = Math.Max(0, state.Start + delta);
                var duration = state.End - state.Start;
                state.Event.StartBeat = Beat.FromValue(start);
                state.Event.EndBeat = Beat.FromValue(start + duration);
            }

            _eventDragMoved = true;
            Invalidate();
            e.Handled = true;
        }
    }

    private double SnapBeat(double beat)
    {
        if (_session!.SnapTime)
        {
            beat = Math.Round(beat * _session.Division, MidpointRounding.AwayFromZero) / _session.Division;
        }

        return Math.Max(0, beat);
    }

    private double SnapX(double stageX) => _session!.SnapX ? _session.Grid.Snap(stageX) : stageX;

    /// <summary>音符中心不得越过音符区左右两条封闭黄线。</summary>
    private double ClampNotePixel(double x, double leftWidth)
    {
        var first = Palette.GridInsetX;
        var last = Math.Max(first + 1, leftWidth - Palette.GridInsetX);
        return Math.Clamp(x, first, last);
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        EndDrag();
        e.Handled = true;
    }

    private void OnPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        CancelDrag();
        e.Handled = true;
    }

    private void CancelDrag()
    {
        if (_dragNote is not null && _noteOrigins.Count > 0)
        {
            ApplyNoteStates(_noteOrigins);
        }

        if (_dragEvent is not null && _eventOrigins.Count > 0)
        {
            ApplyEventStates(_eventOrigins);
        }

        _dragNote = null;
        _dragEvent = null;
        _marqueeArea = MarqueeArea.None;
        Invalidate();
    }

    private void EndDrag()
    {
        if (_marqueeArea != MarqueeArea.None)
        {
            ApplyMarquee();
            _marqueeArea = MarqueeArea.None;
            Invalidate();
            return;
        }

        if (_dragNote is not null)
        {
            var note = _dragNote;
            _dragNote = null;
            if (!_noteDragMoved || _session is null || _noteOrigins.Count == 0)
            {
                return;
            }

            var finals = _noteOrigins.Select(state =>
                new NoteDragOrigin(state.Note, state.Note.StartBeat.Value, state.Note.EndBeat.Value, state.Note.PositionX)).ToList();
            var origins = _noteOrigins.ToList();
            ApplyNoteStates(origins);
            if (_editor is not null)
            {
                _editor.Undo.Push(new DelegateAction($"移动 {origins.Count} 个音符",
                    () => ApplyNoteStates(finals), () => ApplyNoteStates(origins)));
            }
            else
            {
                ApplyNoteStates(finals);
            }

            _session.Document.IsDirty = true;
            RaiseSelectionChanged();
            return;
        }

        if (_dragEvent is not null)
        {
            var item = _dragEvent;
            _dragEvent = null;
            if (!_eventDragMoved || _session is null || _eventOrigins.Count == 0)
            {
                return;
            }

            var finals = _eventOrigins.Select(state =>
                new EventDragOrigin(state.Event, state.Event.StartBeat.Value, state.Event.EndBeat.Value,
                    state.StartValue, state.EndValue)).ToList();
            var origins = _eventOrigins.ToList();
            ApplyEventStates(origins);
            if (_editor is not null)
            {
                _editor.Undo.Push(new DelegateAction($"移动 {origins.Count} 个事件",
                    () => ApplyEventStates(finals), () => ApplyEventStates(origins)));
            }
            else
            {
                ApplyEventStates(finals);
            }

            _session.Document.IsDirty = true;
            RaiseSelectionChanged();
        }
    }

    private static void ApplyNoteStates(IEnumerable<NoteDragOrigin> states)
    {
        foreach (var state in states)
        {
            state.Note.StartBeat = Beat.FromValue(state.Beat);
            state.Note.EndBeat = Beat.FromValue(state.End);
            state.Note.PositionX = state.X;
        }
    }

    private static void ApplyEventStates(IEnumerable<EventDragOrigin> states)
    {
        foreach (var state in states)
        {
            state.Event.StartBeat = Beat.FromValue(state.Start);
            state.Event.EndBeat = Beat.FromValue(state.End);
        }
    }

    private void ApplyMarquee()
    {
        if (_session is null || _session.CurrentLine is null)
        {
            return;
        }

        var viewport = _session.Viewport;
        var left = Math.Min(_marqueeStartX, _marqueeCurrentX);
        var right = Math.Max(_marqueeStartX, _marqueeCurrentX);
        var top = Math.Min(_marqueeStartY, _marqueeCurrentY);
        var bottom = Math.Max(_marqueeStartY, _marqueeCurrentY);

        if (_marqueeArea == MarqueeArea.Notes)
        {
            if (!_marqueeAppend)
            {
                _session.SelectedNotes.Clear();
            }

            var noteRegion = RegionFor(WorkspaceContent.Notes, _canvas.ActualWidth);
            foreach (var note in _session.CurrentLine.Notes)
            {
                var x = noteRegion.Left + Palette.GridInsetX + viewport.StageXToPixel(note.PositionX);
                var y = viewport.YAtBeat(note.StartBeat.Value);
                if (x >= left && x <= right && y >= top && y <= bottom)
                {
                    _session.SelectedNotes.Add(note);
                }
            }
        }
        else if (_marqueeArea == MarqueeArea.Events)
        {
            if (!_marqueeAppend)
            {
                _session.SelectedEvents.Clear();
            }

            var layout = Layout(_canvas.ActualWidth);
            var channelWidth = ChannelWidth(layout.RightWidth);
            var barWidth = Math.Max(6, channelWidth * 0.62);
            for (var channel = 0; channel < ActiveTracks.Count; channel++)
            {
                var barX = layout.RightLeft + Palette.GridInsetX + channel * channelWidth + (channelWidth - barWidth) / 2;
                if (barX + barWidth < left || barX > right)
                {
                    continue;
                }

                foreach (var item in _session.CurrentLine.Track(ActiveTracks[channel], _session.CurrentLayer))
                {
                    var eventTop = viewport.YAtBeat(item.EndBeat.Value);
                    var eventBottom = viewport.YAtBeat(item.StartBeat.Value);
                    if (eventBottom >= top && eventTop <= bottom)
                    {
                        _session.SelectedEvents.Add(item);
                    }
                }
            }
        }

        RaiseSelectionChanged();
    }

    /// <summary>Q/W/E：在当前指针位置放置瞬时音符。</summary>
    public string PlaceNoteAtPointer(NoteType type)
    {
        if (_session?.CurrentLine is null || _editor is null)
        {
            return "没有可编辑的判定线";
        }

        var region = RegionAt(_lastPointerPosition.X, _canvas.ActualWidth);
        if (region.Content != WorkspaceContent.Notes)
        {
            return "指针不在音符区";
        }

        var viewport = _session.Viewport;
        var beat = SnapBeat(viewport.BeatAtY(_lastPointerPosition.Y));
        var stageX = SnapX(viewport.PixelToStageX(
            ClampNotePixel(_lastPointerPosition.X - region.Left, region.Width) - Palette.GridInsetX));
        var note = _editor.PlaceNote(_session.CurrentLine, type, Beat.FromValue(beat), stageX, layer: _session.CurrentNoteLayer);
        _session.SelectedNotes.Clear();
        _session.SelectedNotes.Add(note);
        RaiseSelectionChanged();
        return $"已放置 {type}";
    }

    /// <summary>
    /// R：第一次按下松开确定类型/轨道/起点；第二次只按纵向坐标确定终点，
    /// 当前鼠标所在区域不再影响放置结果。
    /// </summary>
    public string HandleRKey()
    {
        if (_session?.CurrentLine is null || _editor is null)
        {
            return "没有可编辑的判定线";
        }

        var region = RegionAt(_lastPointerPosition.X, _canvas.ActualWidth);
        var viewport = _session.Viewport;
        var beat = SnapBeat(viewport.BeatAtY(_lastPointerPosition.Y));

        if (_pendingPlacement == PendingPlacement.None)
        {
            if (region.Content == WorkspaceContent.Notes)
            {
                _pendingPlacement = PendingPlacement.Hold;
                _pendingStartBeat = beat;
                _pendingStageX = SnapX(viewport.PixelToStageX(
                    ClampNotePixel(_lastPointerPosition.X - region.Left, region.Width) - Palette.GridInsetX));
                Invalidate();
                return "Hold 起点已设置，移动鼠标后再次按 R 确定终点";
            }

            if (region.Content != WorkspaceContent.Events)
            {
                return "指针不在编辑区内";
            }

            var channelWidth = ChannelWidth(region.Width);
            var channel = (int)((_lastPointerPosition.X - region.Left - Palette.GridInsetX) / Math.Max(1, channelWidth));
            if (channel < 0 || channel >= ActiveTracks.Count)
            {
                return "指针不在事件轨道内";
            }

            _pendingPlacement = PendingPlacement.Event;
            _pendingStartBeat = beat;
            _pendingChannel = channel;
            Invalidate();
            return "事件起点已设置，移动鼠标后再次按 R 确定终点";
        }

        if (beat <= _pendingStartBeat + 1e-9)
        {
            Invalidate();
            return _pendingPlacement == PendingPlacement.Hold
                ? "Hold 终点必须晚于起点"
                : "事件终点必须晚于起点";
        }

        if (_pendingPlacement == PendingPlacement.Hold)
        {
            var note = _editor.PlaceNote(_session.CurrentLine, NoteType.Hold,
                Beat.FromValue(_pendingStartBeat), _pendingStageX);
            note.EndBeat = Beat.FromValue(beat);
            _session.Document.IsDirty = true;
            _session.SelectedNotes.Clear();
            _session.SelectedNotes.Add(note);
            _pendingPlacement = PendingPlacement.None;
            RaiseSelectionChanged();
            return "已放置 Hold";
        }

        var kind = ActiveTracks[Math.Clamp(_pendingChannel, 0, ActiveTracks.Count - 1)];
        var value = CurrentValue(_session.CurrentLine, kind, _session.CurrentLayer, _pendingStartBeat);
        var item = _editor.AddEvent(_session.CurrentLine, kind, _session.CurrentLayer,
            Beat.FromValue(_pendingStartBeat), value, value, Beat.FromValue(beat));
        _session.SelectedEvents.Clear();
        _session.SelectedEvents.Add(item);
        _pendingPlacement = PendingPlacement.None;
        RaiseSelectionChanged();
        return $"已放置 {kind.DisplayName()}事件";
    }

    public void CancelPendingPlacement()
    {
        _pendingPlacement = PendingPlacement.None;
        Invalidate();
    }

    private double PendingEndBeat(EditViewport viewport) =>
        SnapBeat(viewport.BeatAtY(_lastPointerPosition.Y));

    private bool PendingIsValid(EditViewport viewport) =>
        PendingEndBeat(viewport) > _pendingStartBeat + 1e-9;

    private void DrawPendingHold(CanvasDrawingSession drawing, EditorSession session, EditViewport viewport,
        double left, double width, double height)
    {
        if (_pendingPlacement != PendingPlacement.Hold)
        {
            return;
        }

        var gridLeft = left + Palette.GridInsetX;
        var x = (float)(gridLeft + viewport.StageXToPixel(_pendingStageX));
        var startY = viewport.YAtBeat(_pendingStartBeat);
        var endY = viewport.YAtBeat(PendingEndBeat(viewport));
        var top = (float)Math.Max(-10, Math.Min(startY, endY));
        var bottom = (float)Math.Min(height + 10, Math.Max(startY, endY));
        var rect = new Rect(x - NoteScale(width) / 2, top, NoteScale(width), Math.Max(2, bottom - top));
        if (PendingIsValid(viewport))
        {
            drawing.FillRoundedRectangle(rect, 4, 4, Windows.UI.Color.FromArgb(120, 60, 230, 90));
        }
        else
        {
            drawing.DrawRectangle(rect, Windows.UI.Color.FromArgb(255, 255, 60, 60), 2f);
        }
    }

    private void DrawPendingEvent(CanvasDrawingSession drawing, EditorSession session, EditViewport viewport,
        double left, double width, double height)
    {
        if (_pendingPlacement != PendingPlacement.Event || _pendingChannel < 0 || _pendingChannel >= ActiveTracks.Count)
        {
            return;
        }

        var channelWidth = ChannelWidth(width);
        var barWidth = Math.Max(6, channelWidth * 0.62);
        var barX = (float)(left + Palette.GridInsetX + _pendingChannel * channelWidth + (channelWidth - barWidth) / 2);
        var startY = viewport.YAtBeat(_pendingStartBeat);
        var endY = viewport.YAtBeat(PendingEndBeat(viewport));
        var top = (float)Math.Max(-10, Math.Min(startY, endY));
        var bottom = (float)Math.Min(height + 10, Math.Max(startY, endY));
        var rect = new Rect(barX, top, (float)barWidth, Math.Max(2, bottom - top));
        if (PendingIsValid(viewport))
        {
            drawing.FillRectangle(rect, Windows.UI.Color.FromArgb(110, 255, 140, 24));
        }
        else
        {
            drawing.DrawRectangle(rect, Windows.UI.Color.FromArgb(255, 255, 60, 60), 2f);
        }
    }

    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (_session?.CurrentLine is null || _editor is null)
        {
            return;
        }

        var position = e.GetPosition(_canvas);
        var region = RegionAt(position.X, _canvas.ActualWidth);
        if (region.Content != WorkspaceContent.Events)
        {
            return;
        }

        var channelWidth = ChannelWidth(region.Width);
        var gridLeft = region.Left + Palette.GridInsetX;
        var channel = (int)((position.X - gridLeft) / Math.Max(1, channelWidth));
        if (channel < 0 || channel >= ActiveTracks.Count)
        {
            return;
        }

        var beat = SnapBeat(_session.Viewport.BeatAtY(position.Y));
        var kind = ActiveTracks[channel];
        var current = CurrentValue(_session.CurrentLine, kind, _session.CurrentLayer, beat);
        var item = _editor.AddEvent(_session.CurrentLine, kind, _session.CurrentLayer, Beat.FromValue(beat), current);
        _session.SelectedEvents.Clear();
        _session.SelectedEvents.Add(item);
        RaiseSelectionChanged();
    }

    private Note? HitTestNote(double x, double y, double width)
    {
        if (_session?.CurrentLine is null)
        {
            return null;
        }

        var viewport = _session.Viewport;
        var scale = NoteScale(width);
        foreach (var note in _session.CurrentLine.Notes)
        {
            if (!_session.Document.IsLayerVisible(note.Layer))
            {
                continue;
            }

            var noteY = viewport.YAtBeat(note.StartBeat.Value);
            var endY = viewport.YAtBeat(note.EndBeat.Value);
            var noteX = Palette.GridInsetX + viewport.StageXToPixel(note.PositionX);
            var noteWidth = BaseWidth(scale, note);
            if (Math.Abs(noteX - x) > noteWidth / 2 + 2)
            {
                continue;
            }

            if (note.Type == NoteType.Hold)
            {
                if (y >= Math.Min(noteY, endY) - 6 && y <= Math.Max(noteY, endY) + 6)
                {
                    return note;
                }
            }
            else if (Math.Abs(noteY - y) <= 9)
            {
                return note;
            }
        }

        return null;
    }

    private LineEvent? HitTestEvent(double x, double y, double width)
    {
        if (_session?.CurrentLine is null)
        {
            return null;
        }

        var viewport = _session.Viewport;
        var channelWidth = ChannelWidth(width);
        var barWidth = Math.Max(6, channelWidth * 0.62);
        var gridLeft = Palette.GridInsetX;
        for (var channel = 0; channel < ActiveTracks.Count; channel++)
        {
            var barX = gridLeft + channel * channelWidth + (channelWidth - barWidth) / 2;
            if (x < barX - 4 || x > barX + barWidth + 4)
            {
                continue;
            }

            foreach (var item in _session.CurrentLine.Track(ActiveTracks[channel], _session.CurrentLayer))
            {
                var top = viewport.YAtBeat(item.EndBeat.Value);
                var bottom = viewport.YAtBeat(item.StartBeat.Value);
                if (y >= Math.Min(top, bottom) - 4 && y <= Math.Max(top, bottom) + 4)
                {
                    return item;
                }
            }
        }

        return null;
    }

    private void RaiseSelectionChanged()
    {
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }
}
