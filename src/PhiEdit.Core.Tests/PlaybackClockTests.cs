using Xunit;

namespace PhiEdit.Core.Tests;

public class PlaybackClockTests
{
    [Fact]
    public void PauseThenPlay_ResumesStopwatch()
    {
        var clock = new PhiEdit.Core.Playback.PlaybackClock();
        clock.Play();
        Thread.Sleep(40);
        clock.Advance(0);

        // Pause() 内部会结算最后一段真实时间，暂停后的位置才是冻结基准。
        clock.Pause();
        var pausedAt = clock.CurrentBeat;
        Thread.Sleep(40);
        clock.Advance(0);
        Assert.Equal(pausedAt, clock.CurrentBeat, 6);

        clock.Play();
        Thread.Sleep(40);
        clock.Advance(0);
        Assert.True(clock.CurrentBeat > pausedAt, "暂停后继续播放，时钟必须重新推进。");
    }

    [Fact]
    public void SeekWhilePaused_DoesNotAdvanceUntilPlay()
    {
        var clock = new PhiEdit.Core.Playback.PlaybackClock();
        clock.SeekToBeat(10);
        clock.Advance(1);
        Assert.Equal(10, clock.CurrentBeat, 6);
    }
}
