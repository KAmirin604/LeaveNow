namespace LeaveNow.Core.Discovery;

/// <summary>Single row (Id = 1): when the next automatic scan is due, and whether automatic scans are paused. The recurring discovery tick checks it.</summary>
public class ScanSchedule
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public DateTimeOffset? NextScanAt { get; private set; }
    public DateTimeOffset? LastStartedAt { get; private set; }
    public DateTimeOffset? LastFinishedAt { get; private set; }
    /// <summary>Stops automatic scans until <see cref="Resume"/>. A manual scan still runs.</summary>
    public bool Paused { get; private set; }

    /// <summary>Never while paused. Otherwise due before the first scan, and once the scheduled time has passed.</summary>
    public bool IsDue(DateTimeOffset now) => !Paused && (NextScanAt is null || NextScanAt <= now);

    public void Started(DateTimeOffset now) => LastStartedAt = now;

    public void Finished(DateTimeOffset now, TimeSpan untilNext)
    {
        LastFinishedAt = now;
        NextScanAt = now + untilNext;
    }

    public void Pause() => Paused = true;

    public void Resume() => Paused = false;
}
