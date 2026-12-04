namespace LeaveNow.Core.Jobs;

/// <summary>Every status change the pipeline allows (design §4). Later milestones add rows here, not checks elsewhere.</summary>
public static class JobStatusTransitions
{
    private static readonly IReadOnlyDictionary<JobStatus, JobStatus[]> Allowed = new Dictionary<JobStatus, JobStatus[]>
    {
        [JobStatus.Discovered] = [JobStatus.Screened, JobStatus.Rejected],
        [JobStatus.Screened] = [JobStatus.BelowThreshold, JobStatus.Scored],
        [JobStatus.BelowThreshold] = [JobStatus.Approved],
        [JobStatus.Scored] = [JobStatus.Notified],
        [JobStatus.Notified] = [JobStatus.Approved, JobStatus.Declined],
        [JobStatus.Approved] = [JobStatus.Tailored, JobStatus.Failed],
        [JobStatus.Tailored] = [JobStatus.Declined, JobStatus.Applying, JobStatus.NeedsManual],
        // Back to Tailored after a question, a dry run or an interrupted form (milestone 6 decision 3).
        [JobStatus.Applying] = [JobStatus.Applied, JobStatus.Failed, JobStatus.Tailored, JobStatus.NeedsManual],
        // Retry goes back to the step that failed: Approved for tailoring, Tailored for applying (design §4).
        [JobStatus.Failed] = [JobStatus.Approved, JobStatus.Tailored],
        [JobStatus.NeedsManual] = [JobStatus.Applied],
    };

    public static bool CanMove(JobStatus from, JobStatus to) =>
        Allowed.TryGetValue(from, out var next) && next.Contains(to);
}
