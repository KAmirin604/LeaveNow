using System.Globalization;
using System.Text.RegularExpressions;
using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;

namespace LeaveNow.Infrastructure.Browser;

/// <summary>
/// The one Chrome window LeaveNow drives (design §4 Rules): installed Chrome, headed, with its own persistent profile
/// in data/browser-profile so site logins survive restarts, separate from the user's everyday Chrome. Scoped: each
/// Hangfire job gets its own and Chrome closes when the job ends. Chrome locks the profile folder, so only jobs on
/// the single-worker browser queue may use it.
/// </summary>
public sealed partial class BrowserSession(
    IOptions<StorageOptions> storage,
    IOptions<BrowserOptions> options,
    TimeProvider clock) : IBrowserSession, IDisposable
{
    // Far enough out to miss a second monitor on either side.
    private const string OffScreenPosition = "--window-position=-10000,-10000";
    // The size every captured page and live run so far was read at; off-screen, Chrome would otherwise pick a smaller
    // one, and both sites switch to narrower layouts below about 1,000 pixels.
    private const string WindowSize = "--window-size=1414,900";

    private IPlaywright? _playwright;
    private IBrowserContext? _context;
    private IPage? _page;
    private bool _contextClosed;

    private string ProfileDirectory => Path.Combine(storage.Value.DataDirectory, "browser-profile");

    public async Task<IPage> PageAsync()
    {
        if (_page is { IsClosed: false })
        {
            return _page;
        }

        if (_context is null || _contextClosed)
        {
            await CloseAsync();
            Directory.CreateDirectory(ProfileDirectory);
            _playwright = await Playwright.CreateAsync();
            _context = await _playwright.Chromium.LaunchPersistentContextAsync(ProfileDirectory, new()
            {
                Channel = options.Value.Channel,
                Headless = options.Value.Headless,
                ViewportSize = ViewportSize.NoViewport,
                Args = options.Value.OffScreen ? [OffScreenPosition, WindowSize] : [WindowSize],
            });
            _contextClosed = false;
            _context.Close += (_, _) => _contextClosed = true;
        }

        _page = _context.Pages.FirstOrDefault(page => !page.IsClosed) ?? await _context.NewPageAsync();
        return _page;
    }

    public async Task<LoadedPage> LoadPageAsync(Uri url, CancellationToken cancellationToken)
    {
        var page = await PageAsync();
        // JobStreet keeps loading background requests and never fires "load"; the settle time covers rendering.
        await page.GotoAsync(url.AbsoluteUri, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Task.Delay(options.Value.PageSettleTime, clock, cancellationToken);
        return new LoadedPage(await page.ContentAsync(), new Uri(page.Url));
    }

    public async Task<string?> SaveDebugCaptureAsync(string label, CancellationToken cancellationToken)
    {
        if (_page is not { IsClosed: false } page)
        {
            return null;
        }

        var directory = Path.Combine(storage.Value.DataDirectory, "debug");
        Directory.CreateDirectory(directory);
        var stem = Path.Combine(directory, $"{clock.GetUtcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{Slug(label)}");
        try
        {
            await File.WriteAllTextAsync(stem + ".html", await page.ContentAsync(), cancellationToken);
            await page.ScreenshotAsync(new() { Path = stem + ".png", FullPage = true });
            return stem;
        }
        catch (PlaywrightException)
        {
            // The page crashed or closed mid-capture; the failure is still recorded on the site, just without files.
            return null;
        }
    }

    public async Task<byte[]?> ScreenshotAsync(CancellationToken cancellationToken)
    {
        if (_page is not { IsClosed: false } page)
        {
            return null;
        }

        try
        {
            return await page.ScreenshotAsync(new() { FullPage = true });
        }
        catch (PlaywrightException)
        {
            return null;
        }
    }

    public async Task ShowWindowAsync()
    {
        var page = await PageAsync();
        var cdp = await _context!.NewCDPSessionAsync(page);
        var window = await cdp.SendAsync("Browser.getWindowForTarget");
        await cdp.SendAsync("Browser.setWindowBounds", new Dictionary<string, object>
        {
            ["windowId"] = window!.Value.GetProperty("windowId").GetInt32(),
            ["bounds"] = new Dictionary<string, object> { ["left"] = 80, ["top"] = 60, ["width"] = 1414, ["height"] = 900, ["windowState"] = "normal" },
        });
        await page.BringToFrontAsync();
    }

    public async Task OpenLoginAsync(Uri loginUrl, CancellationToken cancellationToken)
    {
        await ShowWindowAsync();
        var page = await PageAsync();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Close += (_, _) => closed.TrySetResult();
        _context!.Close += (_, _) => closed.TrySetResult();
        await page.GotoAsync(loginUrl.AbsoluteUri);
        await Task.WhenAny(closed.Task, Task.Delay(options.Value.LoginWindowTimeout, clock, cancellationToken));
    }

    public async ValueTask DisposeAsync() => await CloseAsync();

    // Hangfire disposes each job's DI scope synchronously.
    public void Dispose() => CloseAsync().GetAwaiter().GetResult();

    private async Task CloseAsync()
    {
        if (_context is not null && !_contextClosed)
        {
            try
            {
                await _context.CloseAsync();
            }
            catch (PlaywrightException)
            {
                // Chrome is already gone.
            }
        }

        _playwright?.Dispose();
        _playwright = null;
        _context = null;
        _page = null;
    }

    private static string Slug(string label) => NonWord().Replace(label.ToLowerInvariant(), "-").Trim('-');

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonWord();
}
