namespace LeaveNow.Infrastructure.Options;

public class BrowserOptions
{
    public const string Section = "Browser";

    /// <summary>"chrome" uses the installed Google Chrome (design §4 Rules), so no Playwright browser download is needed.</summary>
    public string Channel { get; set; } = "chrome";
    /// <summary>Always false in the app so the user can see what LeaveNow does. Only tests set it to true.</summary>
    public bool Headless { get; set; }
    /// <summary>How long the login window stays open if the user never closes it.</summary>
    public TimeSpan LoginWindowTimeout { get; set; } = TimeSpan.FromMinutes(15);
    /// <summary>How long a job page opened for walking its apply form stays open if the user never closes it.</summary>
    public TimeSpan FormWalkTimeout { get; set; } = TimeSpan.FromMinutes(60);
    /// <summary>How long a page gets to fill in after its DOM loads, before it is read.</summary>
    public TimeSpan PageSettleTime { get; set; } = TimeSpan.FromSeconds(5);
}
