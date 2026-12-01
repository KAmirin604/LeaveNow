namespace LeaveNow.Tests;

/// <summary>A clock that only moves when the test moves it. Timers (Task.Delay) still use real time.</summary>
public sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}
