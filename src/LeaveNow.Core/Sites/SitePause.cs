namespace LeaveNow.Core.Sites;

public enum SitePauseReason
{
    Captcha,
    LoggedOut,
    RepeatedFailures,
}

/// <summary>Pause the site once the problem has happened <paramref name="AfterFailures"/> times in a row, for <paramref name="Duration"/> (null: until the user resumes it).</summary>
public sealed record PauseRule(SitePauseReason Reason, int AfterFailures, TimeSpan? Duration);
