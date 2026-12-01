using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Sites;

/// <summary>
/// One row per site (design §5): whether discovery may use it now. Problems pause it per
/// <see cref="DiscoveryPolicy.PauseRuleFor"/>; only <see cref="Resume"/> or an expired pause un-pauses it.
/// </summary>
public class SiteState
{
    public JobSource Site { get; set; }
    public SitePauseReason? PauseReason { get; private set; }
    /// <summary>When the pause ends. Null while paused means until the user resumes the site.</summary>
    public DateTimeOffset? PausedUntil { get; private set; }
    public int ConsecutiveFailures { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset? LastScanAt { get; private set; }
    /// <summary>Applying fills forms but stops before Submit while true (design §8). Used from milestone 6.</summary>
    public bool DryRunOnly { get; set; } = true;

    public bool IsPaused(DateTimeOffset now) => PauseReason is not null && (PausedUntil is null || PausedUntil > now);

    /// <summary>False while paused. Otherwise clears a pause that has run out and returns true.</summary>
    public bool TryBeginScan(DateTimeOffset now)
    {
        if (IsPaused(now))
        {
            return false;
        }

        if (PauseReason is not null)
        {
            Resume();
        }

        return true;
    }

    public void RecordSuccess()
    {
        ConsecutiveFailures = 0;
        LastError = null;
    }

    public void RecordProblem(SiteProblem problem, string detail, DateTimeOffset now, DiscoveryPolicy policy)
    {
        ConsecutiveFailures++;
        LastError = $"{problem}: {detail}";
        var rule = policy.PauseRuleFor(problem);
        if (ConsecutiveFailures >= rule.AfterFailures)
        {
            PauseReason = rule.Reason;
            PausedUntil = rule.Duration is { } duration ? now + duration : null;
        }
    }

    public void MarkScanned(DateTimeOffset now) => LastScanAt = now;

    public void Resume()
    {
        PauseReason = null;
        PausedUntil = null;
        ConsecutiveFailures = 0;
        LastError = null;
    }
}
