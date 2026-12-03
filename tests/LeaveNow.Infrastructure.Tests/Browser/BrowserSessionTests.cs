using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Tests;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Browser;

/// <summary>Drives the installed Google Chrome headless against local files: never a real site, never a visible window.</summary>
public sealed class BrowserSessionTests : IDisposable
{
    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("leavenow-browser-tests-").FullName;
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Chrome can hold profile files for a moment after it exits; the OS temp cleanup gets them later.
        }
    }

    private BrowserSession Create(TimeSpan? loginWindowTimeout = null) => new(
        MsOptions.Create(new StorageOptions { DataDirectory = _dataDirectory }),
        MsOptions.Create(new BrowserOptions
        {
            Headless = true,
            LoginWindowTimeout = loginWindowTimeout ?? TimeSpan.FromMinutes(15),
            PageSettleTime = TimeSpan.Zero,
        }),
        _clock);

    private string LocalPage(string body)
    {
        var path = Path.Combine(_dataDirectory, $"page-{Guid.NewGuid():N}.html");
        File.WriteAllText(path, $"<html><head><title>Test</title></head><body>{body}</body></html>");
        return new Uri(path).AbsoluteUri;
    }

    [Fact]
    public async Task Keeps_the_chrome_profile_in_the_data_directory()
    {
        await using var session = Create();

        var page = await session.PageAsync();
        await page.GotoAsync(LocalPage("<p>hello</p>"));

        Assert.NotEmpty(Directory.EnumerateFileSystemEntries(Path.Combine(_dataDirectory, "browser-profile")));
    }

    [Fact]
    public async Task Loading_a_page_returns_its_rendered_html_and_address()
    {
        await using var session = Create();
        var address = new Uri(LocalPage("<p id=\"static\">from the file</p><script>document.body.insertAdjacentHTML('beforeend', '<p>added by script</p>')</script>"));

        var page = await session.LoadPageAsync(address, CancellationToken.None);

        Assert.Equal(address, page.Url);
        Assert.Contains("from the file", page.Html);
        Assert.Contains("<p>added by script</p>", page.Html);
    }

    [Fact]
    public async Task Debug_capture_saves_the_page_html_and_a_screenshot()
    {
        await using var session = Create();
        var page = await session.PageAsync();
        await page.GotoAsync(LocalPage("<h1>Selector missing here</h1>"));

        var stem = await session.SaveDebugCaptureAsync("LinkedIn search", CancellationToken.None);

        Assert.Equal(Path.Combine(_dataDirectory, "debug", "20261201-093000-linkedin-search"), stem);
        Assert.Contains("Selector missing here", await File.ReadAllTextAsync(stem + ".html"));
        Assert.True(new FileInfo(stem + ".png").Length > 0);
    }

    [Fact]
    public async Task Debug_capture_before_any_page_is_open_does_nothing()
    {
        await using var session = Create();

        Assert.Null(await session.SaveDebugCaptureAsync("LinkedIn search", CancellationToken.None));
        Assert.False(Directory.Exists(Path.Combine(_dataDirectory, "browser-profile")));
    }

    [Fact]
    public async Task The_login_window_gives_up_after_the_timeout()
    {
        await using var session = Create(loginWindowTimeout: TimeSpan.FromSeconds(1));
        var loginPage = new Uri(LocalPage("<h1>Sign in</h1>"));

        await session.OpenLoginAsync(loginPage, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(loginPage.AbsoluteUri, (await session.PageAsync()).Url);
    }
}
