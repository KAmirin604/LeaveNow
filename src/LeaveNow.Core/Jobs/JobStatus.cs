namespace LeaveNow.Core.Jobs;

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
