using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Applying;

/// <summary>A Tailored job waiting to be applied to.</summary>
/// <param name="TailoredAt">When its resume was made; the oldest goes first.</param>
/// <param name="ReadyFrom">When the cancel window started (its PDF was sent). Null while it hasn't started.</param>
/// <param name="HasDryRun">A dry run of this job has already finished.</param>
public sealed record ApplyCandidate(
    int JobId,
    JobSource Site,
    ApplyType ApplyType,
    DateTimeOffset TailoredAt,
    DateTimeOffset? ReadyFrom,
    bool HasOpenQuestion,
    bool HasDryRun);

/// <param name="CanApply">The site's adapter can fill its forms (decision 8).</param>
public sealed record SiteApplyState(bool CanApply, bool Paused, bool DryRunOnly);

/// <param name="RealAttemptsToday">See <see cref="ApplyScheduler.CountToday"/>.</param>
/// <param name="NextApplyAt">The latest <see cref="ApplicationAttempt.NextApplyAt"/>, if any.</param>
public sealed record ApplyHistory(int RealAttemptsToday, DateTimeOffset? NextApplyAt);

public sealed record ApplyRules(TimeSpan CancelWindow, int DailyCap, TimeSpan MinGap, TimeSpan MaxGap);

/// <param name="SendToUser">External jobs to hand to the user; they need no form, so all go at once.</param>
/// <param name="Apply">The one job whose form to open now, if any.</param>
/// <param name="CapReached">A job was ready but today's cap stopped it.</param>
public sealed record ApplyPlan(IReadOnlyList<int> SendToUser, int? Apply, bool CapReached);

/// <summary>What one apply tick does (design §4 step 6, milestone 6 decisions 4 to 6).</summary>
public static class ApplyScheduler
{
    public static ApplyPlan Plan(
        IReadOnlyList<ApplyCandidate> candidates,
        IReadOnlyDictionary<JobSource, SiteApplyState> sites,
        ApplyHistory history,
        ApplyRules rules,
        DateTimeOffset now)
    {
        var ready = candidates
            .Where(c => c.ReadyFrom is { } from && now >= from + rules.CancelWindow && !c.HasOpenQuestion)
            .OrderBy(c => c.TailoredAt)
            .ThenBy(c => c.JobId)
            .ToList();
        var toUser = ready.Where(c => c.ApplyType == ApplyType.External).Select(c => c.JobId).ToList();
        var next = ready.FirstOrDefault(c => c.ApplyType != ApplyType.External && CanOpenForm(c, sites));
        if (next is null || history.NextApplyAt > now)
        {
            return new ApplyPlan(toUser, null, false);
        }

        return history.RealAttemptsToday >= rules.DailyCap
            ? new ApplyPlan(toUser, null, true)
            : new ApplyPlan(toUser, next.JobId, false);
    }

    /// <summary>Real attempts started on the local day of <paramref name="now"/> (design §5's daily cap).</summary>
    public static int CountToday(IEnumerable<ApplicationAttempt> attempts, DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        return attempts.Count(a => a.CountsTowardCap && DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(a.StartedAt, zone).DateTime) == today);
    }

    /// <summary>The random wait after an attempt before the next form opens.</summary>
    public static TimeSpan NextGap(ApplyRules rules, IRandom random) =>
        rules.MinGap + (rules.MaxGap - rules.MinGap) * random.NextDouble();

    // A finished dry run isn't repeated while the site stays dry-run only (decision 5).
    private static bool CanOpenForm(ApplyCandidate candidate, IReadOnlyDictionary<JobSource, SiteApplyState> sites) =>
        sites.TryGetValue(candidate.Site, out var site)
        && site.CanApply
        && !site.Paused
        && !(candidate.HasDryRun && site.DryRunOnly);
}
