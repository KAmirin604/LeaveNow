namespace LeaveNow.Core.Sites;

public enum SiteProblem
{
    /// <summary>A CAPTCHA or "unusual activity" page. Never bypassed.</summary>
    Captcha,
    /// <summary>The site showed its login page.</summary>
    LoggedOut,
    /// <summary>The page didn't look as expected: missing element, timeout, error page.</summary>
    PageFailed,
}

public sealed class SiteProblemException(SiteProblem problem, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public SiteProblem Problem { get; } = problem;
}
