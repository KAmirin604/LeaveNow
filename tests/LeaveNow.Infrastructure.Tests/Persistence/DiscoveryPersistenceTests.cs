using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Tests.Persistence;

public sealed class DiscoveryPersistenceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private async Task<SavedSearch> AddSearchAsync()
    {
        await using var db = _db.Create();
        var search = new SavedSearch { Keywords = "Backend" };
        db.SavedSearches.Add(search);
        await db.SaveChangesAsync();
        return search;
    }

    [Fact]
    public async Task Both_sites_start_active_and_dry_run_only()
    {
        await using var db = _db.Create();

        var states = await db.SiteStates.ToListAsync();

        Assert.Equal([JobSource.LinkedIn, JobSource.JobStreet], states.Select(s => s.Site).Order());
        Assert.All(states, state =>
        {
            Assert.False(state.IsPaused(Now));
            Assert.True(state.DryRunOnly);
            Assert.Equal(0, state.ConsecutiveFailures);
        });
    }

    [Fact]
    public async Task A_site_pause_round_trips()
    {
        await using (var db = _db.Create())
        {
            var linkedIn = await db.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn);
            linkedIn.RecordProblem(SiteProblem.Captcha, "Unusual activity", Now, new DiscoveryPolicy());
            linkedIn.MarkScanned(Now);
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var saved = await fresh.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn);

        Assert.Equal(SitePauseReason.Captcha, saved.PauseReason);
        Assert.Equal(Now.AddHours(24), saved.PausedUntil);
        Assert.Equal(1, saved.ConsecutiveFailures);
        Assert.Equal("Captcha: Unusual activity", saved.LastError);
        Assert.Equal(Now, saved.LastScanAt);
    }

    [Fact]
    public async Task The_scan_schedule_row_exists_and_round_trips()
    {
        await using (var db = _db.Create())
        {
            var schedule = await db.ScanSchedules.SingleAsync();
            Assert.True(schedule.IsDue(Now));
            schedule.Started(Now);
            schedule.Finished(Now.AddMinutes(5), TimeSpan.FromHours(3));
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var saved = await fresh.ScanSchedules.SingleAsync();

        Assert.Equal(ScanSchedule.SingletonId, saved.Id);
        Assert.Equal(Now, saved.LastStartedAt);
        Assert.Equal(Now.AddMinutes(5).AddHours(3), saved.NextScanAt);
    }

    [Fact]
    public async Task A_rejected_job_round_trips_with_its_discovery_fields()
    {
        var search = await AddSearchAsync();
        await using (var db = _db.Create())
        {
            var job = JobPosting.Discover(
                JobSource.JobStreet,
                new JobSummary("js-1", "Backend Developer", "Acme Sdn Bhd", "Penang", "https://my.jobstreet.com/job/1", "RM 8,000 - 9,000 per month", Now.AddDays(-1)),
                search.Id,
                Now);
            job.ApplyDetails(new JobDetails("Build APIs.", ApplyType.External), Now.AddMinutes(1));
            job.Reject("Excluded company: Acme");
            db.Jobs.Add(job);
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var saved = await fresh.Jobs.SingleAsync();

        Assert.Equal(JobStatus.Rejected, saved.Status);
        Assert.Equal("Excluded company: Acme", saved.RejectReason);
        Assert.Equal("RM 8,000 - 9,000 per month", saved.SalaryText);
        Assert.Equal(Now.AddDays(-1), saved.PostedAt);
        Assert.Equal(search.Id, saved.SavedSearchId);
        Assert.Equal("backend developer|acme", saved.DedupeKey);
        Assert.Equal(Now.AddMinutes(1), saved.DetailsFetchedAt);
        Assert.Equal(ApplyType.External, saved.ApplyType);
    }

    [Fact]
    public async Task Deleting_a_saved_search_keeps_its_jobs()
    {
        var search = await AddSearchAsync();
        await using (var db = _db.Create())
        {
            db.Jobs.Add(JobPosting.Discover(
                JobSource.LinkedIn,
                new JobSummary("li-1", "Backend Developer", "Acme", null, "https://www.linkedin.com/jobs/view/1", null, null),
                search.Id,
                Now));
            await db.SaveChangesAsync();
        }

        await using (var db = _db.Create())
        {
            await db.SavedSearches.Where(s => s.Id == search.Id).ExecuteDeleteAsync();
        }

        await using var fresh = _db.Create();
        Assert.Null((await fresh.Jobs.SingleAsync()).SavedSearchId);
    }
}
