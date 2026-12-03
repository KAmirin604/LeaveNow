using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Sites;
using LeaveNow.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Discovery;

public sealed class DiscoveryJobsTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
    private readonly FixtureJobSite _site = new(JobSource.LinkedIn, new SiteFixture
    {
        Pages = [[new JobSummary("1", "Backend Developer", "Acme", null, "https://jobs.example/1", null, null)]],
        Details = new() { ["https://jobs.example/1"] = new JobDetails("Build APIs.", ApplyType.InSite) },
    });

    public void Dispose() => _db.Dispose();

    private async Task AddSearchAndScheduleAsync(TimeSpan? nextScanIn)
    {
        await using var db = _db.Create();
        db.SavedSearches.Add(new SavedSearch { Keywords = "Backend" });
        if (nextScanIn is { } wait)
        {
            (await db.ScanSchedules.SingleAsync()).Finished(_clock.Now, wait);
        }

        await db.SaveChangesAsync();
    }

    private async Task RunAsync(Func<DiscoveryJobs, Task> job)
    {
        await using var db = _db.Create();
        var options = MsOptions.Create(new DiscoveryOptions());
        var random = new FixedRandom(0.5);
        var runner = new DiscoveryRunner(
            db, [_site], new FakeBrowserSession(), new RecordingJobClient(), new RecordingDelay(), random, _clock, options, NullLogger<DiscoveryRunner>.Instance);
        await job(new DiscoveryJobs(db, runner, random, _clock, options));
    }

    private async Task<ScanSchedule> ScheduleAsync()
    {
        await using var db = _db.Create();
        return await db.ScanSchedules.AsNoTracking().SingleAsync();
    }

    [Fact]
    public async Task The_tick_scans_when_due_and_schedules_the_next_scan_2_to_4_hours_later()
    {
        await AddSearchAndScheduleAsync(nextScanIn: null);

        await RunAsync(jobs => jobs.TickAsync(CancellationToken.None));

        Assert.Equal([1], _site.PagesRequested);
        var schedule = await ScheduleAsync();
        Assert.Equal(_clock.Now, schedule.LastStartedAt);
        Assert.Equal(_clock.Now, schedule.LastFinishedAt);
        Assert.Equal(_clock.Now.AddHours(3), schedule.NextScanAt);
    }

    [Fact]
    public async Task The_tick_does_nothing_before_the_next_scan_is_due()
    {
        await AddSearchAndScheduleAsync(nextScanIn: TimeSpan.FromHours(3));
        _clock.Advance(TimeSpan.FromHours(2));

        await RunAsync(jobs => jobs.TickAsync(CancellationToken.None));

        Assert.Empty(_site.PagesRequested);
        Assert.Null((await ScheduleAsync()).LastStartedAt);
    }

    [Fact]
    public async Task Scan_now_runs_even_when_no_scan_is_due()
    {
        await AddSearchAndScheduleAsync(nextScanIn: TimeSpan.FromHours(3));

        await RunAsync(jobs => jobs.ScanNowAsync(CancellationToken.None));

        Assert.Equal([1], _site.PagesRequested);
    }
}
