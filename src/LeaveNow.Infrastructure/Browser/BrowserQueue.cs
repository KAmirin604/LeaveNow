namespace LeaveNow.Infrastructure.Browser;

/// <summary>The Hangfire queue whose single worker runs every job that drives Chrome (design §4 Rules).</summary>
public static class BrowserQueue
{
    public const string Name = "browser";
}
