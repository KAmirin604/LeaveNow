namespace LeaveNow.Core.Jobs;

/// <summary>How a job is applied to, in the words the alert and the dashboard show.</summary>
public static class ApplyLabel
{
    /// <summary>Null when the listing didn't say.</summary>
    public static string? Describe(JobSource source, ApplyType applyType) => applyType switch
    {
        ApplyType.InSite => $"Quick apply on {source}",
        ApplyType.External => "Apply on the company's site",
        _ => null,
    };
}
