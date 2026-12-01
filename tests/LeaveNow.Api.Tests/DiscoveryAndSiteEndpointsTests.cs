using System.Net;
using System.Net.Http.Json;
using LeaveNow.Api.Endpoints;
using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LeaveNow.Api.Tests;

public sealed class DiscoveryAndSiteEndpointsTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public DiscoveryAndSiteEndpointsTests() => _client = _factory.CreateAppClient();

    public void Dispose() => _factory.Dispose();

    private async Task<List<SiteEndpoints.SiteResponse>> SitesAsync() =>
        (await _client.GetFromJsonAsync<List<SiteEndpoints.SiteResponse>>("/api/sites", TestJson.Options))!;

    [Fact]
    public async Task Discovery_status_reports_auto_scan_and_the_schedule()
    {
        var status = await _client.GetFromJsonAsync<DiscoveryEndpoints.DiscoveryStatus>("/api/discovery", TestJson.Options);

        Assert.False(status!.AutoScan);
        Assert.Null(status.NextScanAt);
        Assert.Null(status.LastFinishedAt);
    }

    [Fact]
    public async Task Scan_now_queues_a_scan()
    {
        var response = await _client.PostAsync("/api/discovery/scan", null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var job = Assert.Single(_factory.Jobs.Created);
        Assert.Equal(typeof(DiscoveryJobs), job.Type);
        Assert.Equal(nameof(DiscoveryJobs.ScanNowAsync), job.Method.Name);
    }

    [Fact]
    public async Task Scan_now_needs_the_app_header()
    {
        var response = await _factory.CreateClient().PostAsync("/api/discovery/scan", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_factory.Jobs.Created);
    }

    [Fact]
    public async Task Sites_start_active_and_dry_run_only()
    {
        var sites = await SitesAsync();

        Assert.Equal([JobSource.LinkedIn, JobSource.JobStreet], sites.Select(site => site.Site));
        Assert.Equal(["LinkedIn", "JobStreet"], sites.Select(site => site.DisplayName));
        Assert.All(sites, site =>
        {
            Assert.False(site.IsPaused);
            Assert.True(site.DryRunOnly);
            Assert.Null(site.LastScanAt);
        });
    }

    [Fact]
    public async Task Resume_unpauses_a_logged_out_site()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LeaveNowDbContext>();
            var linkedIn = await db.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn);
            linkedIn.RecordProblem(SiteProblem.LoggedOut, "Login page shown", DateTimeOffset.UtcNow, new DiscoveryPolicy());
            await db.SaveChangesAsync();
        }

        var paused = (await SitesAsync()).Single(site => site.Site == JobSource.LinkedIn);
        Assert.True(paused.IsPaused);
        Assert.Equal(SitePauseReason.LoggedOut, paused.PauseReason);
        Assert.Equal("LoggedOut: Login page shown", paused.LastError);

        var response = await _client.PostAsync("/api/sites/linkedin/resume", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var resumed = await response.Content.ReadFromJsonAsync<SiteEndpoints.SiteResponse>(TestJson.Options);
        Assert.False(resumed!.IsPaused);
        Assert.Null(resumed.PauseReason);
        Assert.False((await SitesAsync()).Single(site => site.Site == JobSource.LinkedIn).IsPaused);
    }

    [Fact]
    public async Task Login_queues_the_login_window_for_that_site()
    {
        var response = await _client.PostAsync("/api/sites/JobStreet/login", null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var job = Assert.Single(_factory.Jobs.Created);
        Assert.Equal(typeof(BrowserJobs), job.Type);
        Assert.Equal(nameof(BrowserJobs.OpenLoginAsync), job.Method.Name);
        Assert.Equal(JobSource.JobStreet, job.Args[0]);
    }

    [Fact]
    public async Task An_unknown_site_is_not_found()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync("/api/sites/monster/resume", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync("/api/sites/monster/login", null)).StatusCode);
        Assert.Empty(_factory.Jobs.Created);
    }
}
