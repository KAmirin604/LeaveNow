using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Notifications;

/// <summary>What a tap on a button does (design §4 and §6).</summary>
public static class JobDecision
{
    /// <summary>
    /// Each button works only while the job is in the status it was sent for, and moves it to one status. Retry's
    /// target is the job's own <see cref="JobPosting.RetryTo"/>, so it isn't here.
    /// </summary>
    private static readonly IReadOnlyDictionary<JobChoice, (JobStatus From, JobStatus To)> Moves = new Dictionary<JobChoice, (JobStatus, JobStatus)>
    {
        [JobChoice.Go] = (JobStatus.Notified, JobStatus.Approved),
        [JobChoice.NoGo] = (JobStatus.Notified, JobStatus.Declined),
        [JobChoice.Later] = (JobStatus.Notified, JobStatus.Notified),
        [JobChoice.Cancel] = (JobStatus.Tailored, JobStatus.Declined),
        [JobChoice.Applied] = (JobStatus.NeedsManual, JobStatus.Applied),
    };

    /// <summary>
    /// The status the tap leads to, or null when the job is no longer waiting for that button. So a repeated tap or a
    /// tap on an old message can't move a job twice. Later keeps the job Notified. Retry goes to
    /// <paramref name="retryTo"/>, the step that failed (design §4).
    /// </summary>
    public static JobStatus? Decide(JobStatus current, JobChoice choice, JobStatus? retryTo)
    {
        if (choice == JobChoice.Retry)
        {
            return current == JobStatus.Failed ? retryTo : null;
        }

        return Moves[choice] is var (from, to) && from == current ? to : null;
    }

    /// <summary>The line an answered message shows. It depends only on the status, so tapping again shows the same text.</summary>
    public static string Describe(JobStatus status) => status switch
    {
        JobStatus.Approved => "Approved: tailoring your resume now",
        JobStatus.Declined => "Declined",
        JobStatus.Notified => "Later: kept in /pending",
        JobStatus.Tailored => "Queued to apply again",
        JobStatus.Applied => "Applied",
        _ => $"Status: {status}",
    };
}
