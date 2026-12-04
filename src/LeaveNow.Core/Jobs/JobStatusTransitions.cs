namespace LeaveNow.Core.Jobs;

/// <summary>Every status change the pipeline allows (design §4). Later milestones add rows here, not checks elsewhere.</summary>
public static class JobStatusTransitions
{
    private static readonly IReadOnlyDictionary<JobStatus, JobStatus[]> Allowed = new Dictionary<JobStatus, JobStatus[]>
    {
        [JobStatus.Discovered] = [JobStatus.Screened, JobStatus.Rejected],
        [JobStatus.Screened] = [JobStatus.BelowThreshold, JobStatus.Scored],
        [JobStatus.Scored] = [JobStatus.Notified],
        [JobStatus.Notified] = [JobStatus.Approved, JobStatus.Declined],
    };

    public static bool CanMove(JobStatus from, JobStatus to) =>
        Allowed.TryGetValue(from, out var next) && next.Contains(to);
}
