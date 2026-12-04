using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Capture;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Tests;
using Microsoft.Extensions.Logging.Abstractions;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Capture;

/// <summary>Headless Chrome on a local file: never a real site, never a visible window.</summary>
public sealed class CaptureCurrentTests : IDisposable
{
    private const string TypedAnswer = "Seven years building payment APIs";

    private static readonly ContactInfo Contact = new()
    {
        FullName = "Aisha Rahman",
        Email = "aisha.rahman@example.com",
        Phone = "+60 12-345 6789",
    };

    private readonly TestDb _db = new();
    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("leavenow-capture-current-").FullName;
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 4, 9, 30, 0, TimeSpan.Zero));
    private readonly FormWalk _walk = new();

    public void Dispose()
    {
        _db.Dispose();
        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Chrome can hold profile files for a moment after it exits; the OS temp cleanup gets them later.
        }
    }

    private BrowserSession CreateBrowser() => new(
        MsOptions.Create(new StorageOptions { DataDirectory = _dataDirectory }),
        MsOptions.Create(new BrowserOptions { Headless = true, PageSettleTime = TimeSpan.Zero }),
        _clock);

    private CaptureJobs CreateJobs(BrowserSession browser) => new(
        browser,
        new CaptureStore(MsOptions.Create(new StorageOptions { DataDirectory = _dataDirectory }), _clock),
        _walk,
        _db.Create(),
        _clock,
        MsOptions.Create(new CaptureOptions()),
        MsOptions.Create(new BrowserOptions { Headless = true }),
        NullLogger<CaptureJobs>.Instance);

    private async Task SaveProfileAsync()
    {
        await using var db = _db.Create();
        db.Profiles.Add(new UserProfile { Data = new ProfileData { Contact = Contact } });
        await db.SaveChangesAsync();
    }

    /// <summary>A form step that shows the contact details and echoes the typed answer back, as a review step would.</summary>
    private string ApplyFormPage()
    {
        var path = Path.Combine(_dataDirectory, "apply-step.html");
        File.WriteAllText(path, """
            <html><body>
              <h1>Apply to Backend Developer</h1>
              <p>Aisha Rahman, aisha.rahman@example.com, 012-345 6789</p>
              <label>Describe your experience <input id="experience" type="text"></label>
              <p id="review"></p>
              <script>
                document.getElementById('experience').addEventListener('input', e =>
                  document.getElementById('review').textContent = 'You wrote: ' + e.target.value)
              </script>
            </body></html>
            """);
        return new Uri(path).AbsoluteUri;
    }

    private static void AssertScrubbed(string scrubbed)
    {
        Assert.Contains("Apply to Backend Developer", scrubbed);
        Assert.DoesNotContain("Aisha", scrubbed);
        Assert.DoesNotContain("Rahman", scrubbed);
        Assert.DoesNotContain("aisha.rahman@example.com", scrubbed);
        Assert.DoesNotContain("345 6789", scrubbed);
        Assert.DoesNotContain(TypedAnswer, scrubbed);
    }

    [Fact]
    public async Task Saves_the_open_page_raw_and_scrubbed_of_contact_details_and_typed_answers()
    {
        await SaveProfileAsync();
        await using var browser = CreateBrowser();
        var page = await browser.PageAsync();
        await page.GotoAsync(ApplyFormPage());
        await page.FillAsync("#experience", TypedAnswer);

        var files = await CreateJobs(browser).CaptureCurrentAsync(JobSource.LinkedIn, CancellationToken.None);

        Assert.Equal("linkedin-apply-form-20261204-093000.html", Path.GetFileName(files.ScrubbedHtml));
        Assert.Contains("Aisha Rahman", await File.ReadAllTextAsync(files.RawHtml));
        Assert.True(new FileInfo(Path.ChangeExtension(files.RawHtml, ".png")).Length > 0);
        AssertScrubbed(await File.ReadAllTextAsync(files.ScrubbedHtml));
        Assert.Equal(new Uri(ApplyFormPage()).AbsoluteUri, page.Url);
    }

    [Fact]
    public async Task A_walk_serves_capture_requests_until_its_window_closes()
    {
        await SaveProfileAsync();
        await using var browser = CreateBrowser();
        var walking = CreateJobs(browser).WalkFormAsync(JobSource.JobStreet, ApplyFormPage(), CancellationToken.None);

        CaptureFiles? files = null;
        for (var tries = 0; files is null && tries < 300; tries++)
        {
            files = await _walk.RequestCaptureAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
            if (files is null)
            {
                await Task.Delay(100);
            }
        }

        Assert.NotNull(files);
        Assert.StartsWith("jobstreet-apply-form-", Path.GetFileName(files.ScrubbedHtml));
        AssertScrubbed(await File.ReadAllTextAsync(files.ScrubbedHtml));

        await (await browser.PageAsync()).CloseAsync();
        await walking.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Null(await _walk.RequestCaptureAsync(TimeSpan.FromSeconds(1), CancellationToken.None));
    }

    [Fact]
    public async Task Without_a_walk_a_capture_request_gets_nothing()
    {
        Assert.Null(await _walk.RequestCaptureAsync(TimeSpan.FromSeconds(1), CancellationToken.None));
    }
}
