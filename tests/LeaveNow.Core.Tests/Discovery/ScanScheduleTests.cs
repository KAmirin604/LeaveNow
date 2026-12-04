using LeaveNow.Core.Discovery;

namespace LeaveNow.Core.Tests.Discovery;

public class ScanScheduleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_new_schedule_is_due_at_once()
    {
        Assert.True(new ScanSchedule().IsDue(Now));
    }

    [Fact]
    public void After_a_scan_the_next_one_is_due_after_the_interval()
    {
        var schedule = new ScanSchedule();

        schedule.Started(Now);
        schedule.Finished(Now.AddMinutes(10), TimeSpan.FromHours(3));

        Assert.Equal(Now, schedule.LastStartedAt);
        Assert.Equal(Now.AddMinutes(10), schedule.LastFinishedAt);
        Assert.Equal(Now.AddMinutes(10).AddHours(3), schedule.NextScanAt);
        Assert.False(schedule.IsDue(Now.AddHours(3)));
        Assert.True(schedule.IsDue(Now.AddMinutes(10).AddHours(3)));
    }

    [Fact]
    public void No_scan_is_due_while_paused_until_resumed()
    {
        var schedule = new ScanSchedule();

        schedule.Pause();

        Assert.True(schedule.Paused);
        Assert.False(schedule.IsDue(Now));

        schedule.Resume();

        Assert.False(schedule.Paused);
        Assert.True(schedule.IsDue(Now));
    }
}
