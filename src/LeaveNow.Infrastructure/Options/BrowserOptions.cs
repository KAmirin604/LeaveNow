namespace LeaveNow.Infrastructure.Options;

public class BrowserOptions
{
    public const string Section = "Browser";

    /// <summary>"chrome" uses the installed Google Chrome (design §4 Rules), so no Playwright browser download is needed.</summary>
    public string Channel { get; set; } = "chrome";
    /// <summary>Always false in the app: sites check a hidden browser far harder than a real window. Only tests set it to true.</summary>
    public bool Headless { get; set; }
    /// <summary>
    /// Opens the real window far off the screen, so scans and applications don't pop up over the user's work. The
    /// login window and the form walk bring it back, since the user works in those.
    /// </summary>
    public bool OffScreen { get; set; } = true;
    /// <summary>How long the login window stays open if the user never closes it.</summary>
    public TimeSpan LoginWindowTimeout { get; set; } = TimeSpan.FromMinutes(15);
    /// <summary>How long a CAPTCHA page stays open for the user to solve. The browser queue waits meanwhile, so keep it short.</summary>
    public TimeSpan CaptchaWindowTimeout { get; set; } = TimeSpan.FromMinutes(10);
    /// <summary>How long a job page opened for walking its apply form stays open if the user never closes it.</summary>
    public TimeSpan FormWalkTimeout { get; set; } = TimeSpan.FromMinutes(60);
    /// <summary>How long a page gets to fill in after its DOM loads, before it is read.</summary>
    public TimeSpan PageSettleTime { get; set; } = TimeSpan.FromSeconds(5);
}
