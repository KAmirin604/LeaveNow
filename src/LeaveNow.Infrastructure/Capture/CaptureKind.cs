namespace LeaveNow.Infrastructure.Capture;

public enum CaptureKind
{
    SearchResults,
    JobDetails,
    Other,
    /// <summary>One step of an apply form, saved as the user walks it by hand.</summary>
    ApplyForm,
}
