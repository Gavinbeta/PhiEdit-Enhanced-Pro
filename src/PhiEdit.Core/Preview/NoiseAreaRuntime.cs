using PhiEdit.Core.Beats;
using PhiEdit.Core.Charts;

namespace PhiEdit.Core.Preview;

/// <summary>
/// 噪域在某一时刻的采样结果。points 为变换后的四角（逻辑坐标 -675..675 / -450..450），
/// 顺序：左下、右下、右上、左上。参考 noise-areas.mjs NoiseAreaRuntime.sample。
/// </summary>
public sealed record NoiseSample(
    NoisePoint[] Points,
    NoisePoint Center,
    string State,
    float Alpha,
    float ActivationMix,
    bool IsInvert,
    double Rotation);

/// <summary>
/// 噪域运行时。按秒采样激活区间、移动/缩放/旋转轨道，输出变换后的多边形。
/// 移植自 rpe-next core/noise-areas.mjs 的 NoiseAreaRuntime，包含瞬时变换的累积锚点语义。
/// </summary>
public sealed class NoiseAreaRuntime
{
    private readonly NoiseArea _area;
    private readonly double _appear;
    private readonly double _disappear;
    private readonly List<(double Start, double End, double OriginalStart, double OriginalEnd, double ReadyFlash)> _intervals;
    private readonly EventTrack _moveX;
    private readonly EventTrack _moveY;
    private readonly AnchoredTrack _rotate;
    private readonly AnchoredTrack _scaleX;
    private readonly AnchoredTrack _scaleY;
    private readonly NoisePoint _center;
    private readonly NoisePoint[] _corners;

    public NoiseAreaRuntime(NoiseArea area, TempoMap tempo)
    {
        _area = area;
        _appear = tempo.SecondsAt(area.AppearTime.Value);
        _disappear = tempo.SecondsAt(area.DisappearTime.Value);
        _intervals = area.ActiveIntervals
            .Select(interval =>
            {
                var start = Math.Max(_appear, tempo.SecondsAt(interval.StartTime.Value));
                var end = Math.Min(_disappear, tempo.SecondsAt(interval.EndTime.Value));
                var originalStart = tempo.SecondsAt(interval.StartTime.Value);
                var originalEnd = tempo.SecondsAt(interval.EndTime.Value);
                return (Start: start, End: end, OriginalStart: originalStart, OriginalEnd: originalEnd, interval.ReadyFlash);
            })
            .Where(item => item.End > item.Start || item.OriginalStart == item.OriginalEnd && item.Start == item.End)
            .OrderBy(item => item.Start)
            .ToList();

        _center = area.Center;
        _moveX = new EventTrack(area.MoveXEvents.Select(ToLineEvent), tempo, 1, _center.X);
        _moveY = new EventTrack(area.MoveYEvents.Select(ToLineEvent), tempo, 1, _center.Y);
        _rotate = new AnchoredTrack(area.RotateEvents, tempo, _center, "rotate");
        _scaleX = new AnchoredTrack(area.ScaleXEvents, tempo, _center, "scaleX");
        _scaleY = new AnchoredTrack(area.ScaleYEvents, tempo, _center, "scaleY");
        var left = Math.Min(area.BottomLeft.X, area.TopRight.X);
        var right = Math.Max(area.BottomLeft.X, area.TopRight.X);
        var bottom = Math.Min(area.BottomLeft.Y, area.TopRight.Y);
        var top = Math.Max(area.BottomLeft.Y, area.TopRight.Y);
        _corners = new[]
        {
            new NoisePoint(left, bottom), new NoisePoint(right, bottom),
            new NoisePoint(right, top), new NoisePoint(left, top),
        };
    }

    private static LineEvent ToLineEvent(NoiseEvent item) => new()
    {
        Kind = EventTrackKind.X,
        StartBeat = item.StartTime,
        EndBeat = item.EndTime,
        StartValue = item.Start,
        EndValue = item.End,
        Easing = item.EasingType,
        EasingLeft = item.EasingLeft,
        EasingRight = item.EasingRight,
        Bezier = item.Bezier,
        BezierPoints = item.BezierPoints,
    };

    public NoiseSample? Sample(double seconds)
    {
        if (seconds + 1e-9 < _appear || seconds >= _disappear)
        {
            return null;
        }

        // 激活状态：active / ready（激活前闪烁）/ disabled
        var active = _intervals.LastOrDefault(item => seconds + 1e-9 >= item.Start && seconds + 1e-9 < item.End);
        var next = _intervals.FirstOrDefault(item => item.Start > seconds);
        var state = "disabled";
        var activationMix = 0.0;
        if (active.Start < active.End && seconds >= active.Start && seconds < active.End)
        {
            state = "active";
            activationMix = 1;
        }
        else if (next.Start > 0 && next.ReadyFlash > 0 && seconds >= next.Start - next.ReadyFlash)
        {
            state = "ready";
            var phase = (seconds - (next.Start - next.ReadyFlash)) / next.ReadyFlash;
            activationMix = (1 + Math.Cos(Math.Clamp(phase, 0, 1) * Math.PI * 6)) / 2;
        }

        var alpha = (float)(0.4 + (0.667 - 0.4) * activationMix);

        var moveX = _moveX.Number(seconds);
        var moveY = _moveY.Number(seconds);
        var rotateValue = _rotate.Sample(seconds);
        var scaleXValue = _scaleX.Sample(seconds);
        var scaleYValue = _scaleY.Sample(seconds);
        var rotation = rotateValue.Value * Math.PI / 180;
        var scaleX = scaleXValue.Value;
        var scaleY = scaleYValue.Value;

        var move = new NoisePoint(moveX - _center.X, moveY - _center.Y);
        var cos = Math.Cos(rotation);
        var sin = Math.Sin(rotation);

        var transformedCenter = ApplyAccumulation(_scaleX, scaleXValue, _center);
        transformedCenter = ApplyAccumulation(_scaleY, scaleYValue, transformedCenter);
        transformedCenter = ApplyAccumulation(_rotate, rotateValue, transformedCenter);

        NoisePoint Transform(NoisePoint point)
        {
            var dx = scaleX * (point.X - _center.X);
            var dy = scaleY * (point.Y - _center.Y);
            var rx = cos * dx + sin * dy;
            var ry = -sin * dx + cos * dy;
            return new NoisePoint(transformedCenter.X + rx + move.X, transformedCenter.Y + ry + move.Y);
        }

        var points = _corners.Select(Transform).ToArray();
        return new NoiseSample(points, Transform(_center), state, alpha, (float)activationMix, _area.IsInvert, rotation);
    }

    private static NoisePoint ApplyAccumulation(AnchoredTrack track, TrackSample sample, NoisePoint point)
    {
        if (sample.Event is null)
        {
            return point;
        }
        var prefix = track.Prefixes.TryGetValue(sample.Event, out var matrix) ? matrix : Identity();
        return Apply(Relative(track.Kind, sample.Event.TransformStart ?? sample.Event.Start,
            sample.Value, sample.Event.Anchor ?? track.Center), Apply(prefix, point));
    }

    private static double[] Identity() => [1, 0, 0, 1, 0, 0];

    private static NoisePoint Apply(double[] matrix, NoisePoint point) => new(
        matrix[0] * point.X + matrix[2] * point.Y + matrix[4],
        matrix[1] * point.X + matrix[3] * point.Y + matrix[5]);

    private static double[] Compose(double[] after, double[] before)
    {
        var origin = Apply(after, new NoisePoint(before[4], before[5]));
        return
        [
            after[0] * before[0] + after[2] * before[1],
            after[1] * before[0] + after[3] * before[1],
            after[0] * before[2] + after[2] * before[3],
            after[1] * before[2] + after[3] * before[3],
            origin.X, origin.Y,
        ];
    }

    private static double[] Relative(string kind, double start, double value, NoisePoint anchor)
    {
        if (kind == "rotate")
        {
            var angle = (value - start) * Math.PI / 180;
            var cosine = Math.Cos(angle);
            var sine = Math.Sin(angle);
            return [cosine, -sine, sine, cosine,
                anchor.X * (1 - cosine) - anchor.Y * sine,
                anchor.Y * (1 - cosine) + anchor.X * sine];
        }
        var ratio = start == 0 ? 1 : value / start;
        var scale = double.IsFinite(ratio) ? ratio : 1;
        return kind == "scaleX" ? [scale, 0, 0, 1, anchor.X * (1 - scale), 0] : [1, 0, 0, scale, 0, anchor.Y * (1 - scale)];
    }

    private sealed record TrackSample(double Value, NoiseEvent? Event);

    private sealed class AnchoredTrack
    {
        private readonly EventTrack _track;
        private readonly List<NoiseEvent> _events;

        public AnchoredTrack(IReadOnlyList<NoiseEvent> source, TempoMap tempo, NoisePoint center, string kind)
        {
            Center = center;
            Kind = kind;
            _events = source.OrderBy(item => item.StartTime.Value).ToList();
            _track = new EventTrack(_events.Select(ToLineEvent), tempo, 1, kind == "rotate" ? 0.0 : 1.0);
            var matrix = Identity();
            NoiseEvent? previous = null;
            foreach (var item in _events)
            {
                if (previous is not null)
                {
                    var anchor = previous.Anchor ?? center;
                    var endpoint = previous.TransformEnd ?? previous.End;
                    matrix = Compose(Relative(kind, previous.TransformStart ?? previous.Start, endpoint, anchor), matrix);
                    matrix = Compose(Relative(kind, endpoint, item.TransformStart ?? item.Start, anchor), matrix);
                }
                Prefixes[item] = matrix;
                previous = item;
            }
        }

        public NoisePoint Center { get; }
        public string Kind { get; }
        public Dictionary<NoiseEvent, double[]> Prefixes { get; } = new();

        public TrackSample Sample(double seconds)
        {
            var entries = _track.Entries;
            var low = 0;
            var high = entries.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (seconds + 1e-9 < entries[middle].Start) high = middle;
                else low = middle + 1;
            }
            if (low == 0) return new TrackSample(_track.Fallback is double value ? value : 0, null);
            var index = low - 1;
            return new TrackSample(EventTrack.ToDouble(_track.Sample(entries[index], seconds)), _events[index]);
        }
    }
}
