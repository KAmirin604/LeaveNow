namespace LeaveNow.Core.Jobs;

public enum ApplyType
{
    Unknown,
    /// <summary>LinkedIn Easy Apply or JobStreet's own form: can be automated.</summary>
    InSite,
    /// <summary>Redirects to the company's own site: sent to the user as NeedsManual.</summary>
    External,
}
