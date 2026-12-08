namespace LeaveNow.Core.Jobs;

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
        [JobStatus.Applying] = [JobStatus.Applied, JobStatus.Failed, JobStatus.Tailored, JobStatus.NeedsManual],
        [JobStatus.Failed] = [JobStatus.Approved, JobStatus.Tailored, JobStatus.Applied, JobStatus.Declined],
        [JobStatus.NeedsManual] = [JobStatus.Applied, JobStatus.Declined],
    };

    public static bool CanMove(JobStatus from, JobStatus to) =>
        Allowed.TryGetValue(from, out var next) && next.Contains(to);
}
