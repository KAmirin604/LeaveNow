namespace LeaveNow.Core.Jobs;

/// <summary>Where a job is in the pipeline. See design Section 1.</summary>
public enum JobStatus
{
    Discovered,
    Rejected,
    Screened,
    BelowThreshold,
    Scored,
    Notified,
    Declined,
    Approved,
    Tailored,
    Applying,
    Applied,
    Failed,
    NeedsManual,
}
