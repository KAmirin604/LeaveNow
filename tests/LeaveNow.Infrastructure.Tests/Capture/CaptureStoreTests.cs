using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Infrastructure.Capture;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Tests;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Capture;

public sealed class CaptureStoreTests : IDisposable
{
    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("leavenow-capture-tests-").FullName;
    private readonly CaptureStore _store;

    public CaptureStoreTests() => _store = new CaptureStore(
        MsOptions.Create(new StorageOptions { DataDirectory = _dataDirectory }),
        new TestClock(new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero)));

    public void Dispose() => Directory.Delete(_dataDirectory, recursive: true);

    [Fact]
    public async Task Saves_the_raw_page_and_a_scrubbed_copy_without_the_screenshot()
    {
        var terms = CaptureScrubber.TermsFrom(new ContactInfo { FullName = "Aisha Rahman" }, []);

        var files = await _store.SaveAsync(
            JobSource.LinkedIn, CaptureKind.SearchResults, new Uri("https://www.linkedin.com/jobs/search/?keywords=dev"),
            "<header>Aisha Rahman</header><h1>Backend Developer</h1>", [1, 2, 3], terms, CancellationToken.None);

        Assert.Equal(Path.Combine(_store.RawDirectory, "linkedin-search-results-20261201-093000.html"), files.RawHtml);
        Assert.Contains("Aisha Rahman", await File.ReadAllTextAsync(files.RawHtml));
        Assert.True(File.Exists(Path.ChangeExtension(files.RawHtml, ".png")));
        var scrubbed = await File.ReadAllTextAsync(files.ScrubbedHtml);
        Assert.DoesNotContain("Aisha", scrubbed);
        Assert.Contains("Backend Developer", scrubbed);
        Assert.Contains("keywords=dev", await File.ReadAllTextAsync(Path.ChangeExtension(files.ScrubbedHtml, ".json")));
        Assert.Equal(
            ["linkedin-search-results-20261201-093000.html", "linkedin-search-results-20261201-093000.json"],
            Directory.GetFiles(_store.ScrubbedDirectory).Select(file => Path.GetFileName(file)).Order());
    }

    [Fact]
    public async Task Keeps_only_the_raw_copy_when_personal_data_survives_scrubbing()
    {
        var terms = CaptureScrubber.TermsFrom(new ContactInfo { FullName = "Li Na" }, []);

        var error = await Assert.ThrowsAsync<CaptureScrubException>(() => _store.SaveAsync(
            JobSource.JobStreet, CaptureKind.JobDetails, new Uri("https://my.jobstreet.com/job/1"),
            """<code>{"name":"Li\u0020Na"}</code>""", [1], terms, CancellationToken.None));

        Assert.Equal(["full name"], error.Leftovers);
        Assert.Single(Directory.GetFiles(_store.RawDirectory, "*.html"));
        Assert.False(Directory.Exists(_store.ScrubbedDirectory));
    }
}
