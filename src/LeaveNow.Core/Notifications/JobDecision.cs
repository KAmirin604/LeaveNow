using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Notifications;

/// <summary>What a tap on a job alert does (design §4 and §6).</summary>
public static class JobDecision
{
    /// <summary>
    /// The status the tap leads to, or null when the job is no longer waiting for an answer. Only a Notified job takes a
    /// tap, so a repeated tap or a tap on an old message can't move a job twice. Later keeps the job Notified.
    /// </summary>
    public static JobStatus? Decide(JobStatus current, JobChoice choice) => current != JobStatus.Notified
        ? null
        : choice switch
        {
            JobChoice.Go => JobStatus.Approved,
            JobChoice.NoGo => JobStatus.Declined,
            JobChoice.Later => JobStatus.Notified,
            _ => throw new ArgumentOutOfRangeException(nameof(choice), choice, null),
        };

    /// <summary>The line an answered alert shows. It depends only on the status, so tapping again shows the same text.</summary>
    public static string Describe(JobStatus status) => status switch
    {
        JobStatus.Approved => "GO: Approved, tailoring comes in milestone 5",
        JobStatus.Declined => "NO GO: Declined",
        JobStatus.Notified => "Later: kept in /pending",
        _ => $"Status: {status}",
    };
}
