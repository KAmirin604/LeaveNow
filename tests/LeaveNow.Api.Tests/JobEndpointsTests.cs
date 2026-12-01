using System.Net;
using System.Net.Http.Json;
using LeaveNow.Api.Endpoints;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace LeaveNow.Api.Tests;

public sealed class JobEndpointsTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public JobEndpointsTests() => _client = _factory.CreateAppClient();

    public void Dispose() => _factory.Dispose();

    private async Task SeedAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LeaveNowDbContext>();
        var search = new SavedSearch { Keywords = "Backend" };
        db.SavedSearches.Add(search);
        await db.SaveChangesAsync();

        var older = JobPosting.Discover(
            JobSource.LinkedIn,
            new JobSummary("1", "Backend Developer", "Acme", "Kuala Lumpur", "https://www.linkedin.com/jobs/view/1", "RM 9,000 - 11,000 per month", null),
            search.Id,
            new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
        older.MoveTo(JobStatus.Screened);
        var newer = JobPosting.Discover(
            JobSource.JobStreet,
            new JobSummary("2", "Senior Engineer", "Globex", null, "https://my.jobstreet.com/job/2", null, null),
            search.Id,
            new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        newer.Reject("Excluded company: Globex");
        db.Jobs.AddRange(older, newer);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Lists_jobs_newest_first_with_what_the_jobs_page_shows()
    {
        await SeedAsync();

        var jobs = (await _client.GetFromJsonAsync<List<JobEndpoints.JobListItem>>("/api/jobs", TestJson.Options))!;

        Assert.Equal(["Senior Engineer", "Backend Developer"], jobs.Select(job => job.Title));
        Assert.Equal(JobSource.JobStreet, jobs[0].Source);
        Assert.Equal(JobStatus.Rejected, jobs[0].Status);
        Assert.Equal("Excluded company: Globex", jobs[0].RejectReason);
        Assert.Equal("Kuala Lumpur", jobs[1].Location);
        Assert.Equal("RM 9,000 - 11,000 per month", jobs[1].SalaryText);
        Assert.Equal("https://www.linkedin.com/jobs/view/1", jobs[1].Url);
        Assert.Equal(JobStatus.Screened, jobs[1].Status);
    }

    [Fact]
    public async Task Filters_by_status_ignoring_case()
    {
        await SeedAsync();

        var jobs = await _client.GetFromJsonAsync<List<JobEndpoints.JobListItem>>("/api/jobs?status=rejected", TestJson.Options);

        Assert.Equal("Senior Engineer", Assert.Single(jobs!).Title);
    }

    [Fact]
    public async Task Rejects_an_unknown_status()
    {
        var response = await _client.GetAsync("/api/jobs?status=Hired");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(TestJson.Options);
        Assert.Contains("status", problem!.Errors.Keys);
    }
}
