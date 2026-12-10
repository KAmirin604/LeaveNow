using Microsoft.Playwright;

namespace LeaveNow.Infrastructure.Browser;

/// <summary>A page as the browser rendered it, and its address after any redirects.</summary>
public sealed record LoadedPage(string Html, Uri Url);

/// <summary>LeaveNow's own Chrome window. Only use it from jobs on the browser queue (see <see cref="BrowserSession"/>).</summary>
public interface IBrowserSession : IAsyncDisposable
{
    /// <summary>The page to drive. Starts Chrome on first use.</summary>
    Task<IPage> PageAsync();

    /// <summary>Opens <paramref name="url"/>, waits for its DOM plus the settle time, and returns the rendered HTML and the address it ended on.</summary>
    Task<LoadedPage> LoadPageAsync(Uri url, CancellationToken cancellationToken);

    /// <summary>Saves the current page's HTML and a screenshot under data/debug. Returns the shared file path without extension, or null if no page is open.</summary>
    Task<string?> SaveDebugCaptureAsync(string label, CancellationToken cancellationToken);

    /// <summary>
    /// The page as it is now, wherever the user has taken it, or null once they close it. Never starts Chrome. Throws a
    /// <see cref="PlaywrightException"/> while the page is between two addresses.
    /// </summary>
    Task<LoadedPage?> CurrentPageAsync();

    /// <summary>A full-page PNG of the current page, or null if no page is open. Never starts Chrome.</summary>
    Task<byte[]?> ScreenshotAsync(CancellationToken cancellationToken);

    /// <summary>Opens <paramref name="loginUrl"/> on screen for the user to log in by hand, and returns when they close the window or the timeout passes.</summary>
    Task OpenLoginAsync(Uri loginUrl, CancellationToken cancellationToken);

    /// <summary>Brings the window onto the screen, in front, for something the user does by hand. Starts Chrome if needed.</summary>
    Task ShowWindowAsync();
}
