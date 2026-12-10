using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;
using LeaveNow.Core.Sites;

namespace LeaveNow.Infrastructure.Notifications;

public class Notice
{
    public int Id { get; set; }
    public required string Text { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public string? DedupeKey { get; set; }

    /// <summary>The site whose CAPTCHA the notice's Solve it now button opens, or null for a notice without a button.</summary>
    public JobSource? CaptchaSite { get; set; }

    public SolveCaptchaCallback? Button => CaptchaSite is { } site ? new SolveCaptchaCallback(site) : null;

    public static Notice SitePaused(SiteState site, DateTimeOffset now) => new()
    {
        Text = $"{JobSites.All[site.Site].DisplayName} is paused. {Explain(site.PauseReason)}",
        CreatedAt = now,
        CaptchaSite = site.PauseReason == SitePauseReason.Captcha ? site.Site : null,
    };

    public static Notice CaptchaGone(JobSource site, DateTimeOffset now) => new()
    {
        Text = $"The CAPTCHA is gone, so {JobSites.All[site].DisplayName} is running again.",
        CreatedAt = now,
    };

    public static Notice CaptchaStillThere(JobSource site, DateTimeOffset now) => new()
    {
        Text = $"{JobSites.All[site].DisplayName} still shows a CAPTCHA, so it stays paused and starts again on its own when the pause ends. Tap {SolveCaptchaCallback.Label} to try again.",
        CreatedAt = now,
        CaptchaSite = site,
    };

    public static Notice CaptchaLoggedOut(JobSource site, DateTimeOffset now) => new()
    {
        Text = $"{JobSites.All[site].DisplayName} showed its login page instead, so it stays paused. Log in with Open login window in Settings, then click Resume.",
        CreatedAt = now,
    };

    public static Notice CaptchaNotWaiting(JobSource site, DateTimeOffset now) => new()
    {
        Text = $"{JobSites.All[site].DisplayName} isn't paused on a CAPTCHA any more, so there's nothing to solve.",
        CreatedAt = now,
    };

    public static Notice ClaudeFailing(string error, DateTimeOffset now, DateOnly localDay) => new()
    {
        Text = $"Claude calls are failing, so new jobs aren't being scored. The jobs stay Screened and are scored again on the next scan. Last error: {MessageHtml.Cut(error, 300)}",
        CreatedAt = now,
        DedupeKey = ClaudeFailingKey(localDay),
    };

    public static string ClaudeFailingKey(DateOnly localDay) => $"claude-failing:{localDay:yyyy-MM-dd}";

    public static Notice ApplyCapReached(int cap, DateTimeOffset now, DateOnly localDay) => new()
    {
        Text = $"Today's cap of {cap} applications is reached. Approved jobs stay queued and LeaveNow applies to them tomorrow.",
        CreatedAt = now,
        DedupeKey = ApplyCapKey(localDay, cap),
    };

    /// <summary>Includes the cap, so raising it the same day sends a new notice when the new cap is reached.</summary>
    public static string ApplyCapKey(DateOnly localDay, int cap) => $"apply-cap:{localDay:yyyy-MM-dd}:{cap}";

    private static string Explain(SitePauseReason? reason) => reason switch
    {
        SitePauseReason.LoggedOut => "It showed its login page. Log in with Open login window in Settings, then click Resume.",
        SitePauseReason.Captcha => $"It showed a CAPTCHA or unusual-activity check, which LeaveNow never solves itself. At your PC? Tap {SolveCaptchaCallback.Label}, solve it in the LeaveNow window, and it starts again as soon as the CAPTCHA is gone. Otherwise it starts again on its own when the pause ends.",
        SitePauseReason.RepeatedFailures => "Its pages kept failing, so its layout may have changed. Check the captures in data/debug, then click Resume in Settings.",
        _ => "",
    };
}
