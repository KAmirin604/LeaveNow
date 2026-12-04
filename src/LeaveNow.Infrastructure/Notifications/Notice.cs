using LeaveNow.Core.Notifications;
using LeaveNow.Core.Sites;

namespace LeaveNow.Infrastructure.Notifications;

/// <summary>
/// A message for the user that isn't a job alert (decision 3 of milestone 4). It is added in the same save as the event
/// it reports, and the Telegram flush sends it, so a notice raised while Telegram is unreachable goes out later.
/// </summary>
public class Notice
{
    public int Id { get; set; }
    public required string Text { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Null until sent.</summary>
    public DateTimeOffset? SentAt { get; set; }
    /// <summary>Unique when set, so a notice that must go out at most once per period can't be added twice.</summary>
    public string? DedupeKey { get; set; }

    public static Notice SitePaused(SiteState site, DateTimeOffset now) => new()
    {
        Text = $"{JobSites.All[site.Site].DisplayName} is paused. {Explain(site.PauseReason)}",
        CreatedAt = now,
    };

    /// <summary>One per local day, however many scoring jobs fail (design §7).</summary>
    public static Notice ClaudeFailing(string error, DateTimeOffset now, DateOnly localDay) => new()
    {
        Text = $"Claude calls are failing, so new jobs aren't being scored. The jobs stay Screened and are scored again on the next scan. Last error: {MessageHtml.Cut(error, 300)}",
        CreatedAt = now,
        DedupeKey = ClaudeFailingKey(localDay),
    };

    public static string ClaudeFailingKey(DateOnly localDay) => $"claude-failing:{localDay:yyyy-MM-dd}";

    /// <summary>One per local day (design §6): approved jobs wait for tomorrow.</summary>
    public static Notice ApplyCapReached(int cap, DateTimeOffset now, DateOnly localDay) => new()
    {
        Text = $"Today's cap of {cap} applications is reached. Approved jobs stay queued and LeaveNow applies to them tomorrow.",
        CreatedAt = now,
        DedupeKey = ApplyCapKey(localDay),
    };

    public static string ApplyCapKey(DateOnly localDay) => $"apply-cap:{localDay:yyyy-MM-dd}";

    private static string Explain(SitePauseReason? reason) => reason switch
    {
        SitePauseReason.LoggedOut => "It showed its login page. Log in with Open login window in Settings, then click Resume.",
        SitePauseReason.Captcha => "It showed a CAPTCHA or unusual-activity check, which LeaveNow never bypasses. Scanning it starts again on its own when the pause ends.",
        SitePauseReason.RepeatedFailures => "Its pages kept failing, so its layout may have changed. Check the captures in data/debug, then click Resume in Settings.",
        _ => "",
    };
}
