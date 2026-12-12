using PhiEdit.Core.Beats;
using PhiEdit.Core.Charts;
using PhiEdit.Core.Preview;
using Xunit;

namespace PhiEdit.Core.Tests;

public class NoiseAreaRuntimeTests
{
    private static TempoMap Tempo => new(new[] { new TempoPoint(Beat.Zero, 120) });

    [Fact]
    public void Sample_InstantTransformChain_UsesCumulativeBaseline()
    {
        var area = new NoiseArea
        {
            BottomLeft = new NoisePoint(-10, -10),
            TopRight = new NoisePoint(10, 10),
            DisappearTime = Beat.FromValue(4),
        };
        area.ScaleXEvents.Add(new NoiseEvent
        {
            StartTime = Beat.Zero, EndTime = Beat.Zero, Start = 1, End = 2,
            TransformStart = 1, TransformEnd = 2, TransformStep = true, Anchor = new NoisePoint(10, 0),
        });
        area.ScaleXEvents.Add(new NoiseEvent
        {
            StartTime = Beat.FromValue(1), EndTime = Beat.FromValue(2), Start = 3, End = 3,
            TransformStart = 3, Anchor = new NoisePoint(0, 0),
        });
        var runtime = new NoiseAreaRuntime(area, Tempo);

        var sample = runtime.Sample(1);

        Assert.NotNull(sample);
        // 按参考 rpe-next cumulativeTrack 语义：前序瞬时事件 transformStart=1→end=2（锚点 x=10）
        // 累积前缀矩阵为 scale(3, anchor=10)，即 x' = 3x - 20。
        // 因此右边界 x=10 → 10，中心 x=0 → -20（已用参考 JS 逐字复算核对）。
        Assert.Equal(10, sample.Points[1].X, 6);
        Assert.Equal(10, sample.Points[2].X, 6);
        Assert.Equal(-20, sample.Center.X, 6);
    }

    [Fact]
    public void Sample_ZeroLengthActivation_IsRetainedButNotActivated()
    {
        var area = new NoiseArea { DisappearTime = Beat.FromValue(4) };
        area.ActiveIntervals.Add(new NoiseInterval
        {
            StartTime = Beat.FromValue(1), EndTime = Beat.FromValue(1), ReadyFlash = 0,
        });

        var sample = new NoiseAreaRuntime(area, Tempo).Sample(1);

        Assert.NotNull(sample);
        Assert.Equal("disabled", sample.State);
    }
}
