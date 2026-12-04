using System.Net;
using System.Net.Http.Json;
using LeaveNow.Api.Endpoints;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Infrastructure.Scoring;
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

    private async Task<(int Scored, int Quick)> SeedScoredAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LeaveNowDbContext>();
        var now = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);
        JobPosting Screened(string id, string title, int minutesAgo)
        {
            var job = new JobPosting
            {
                ExternalId = id, Title = title, Company = "Acme", Url = $"https://www.linkedin.com/jobs/view/{id}", DiscoveredAt = now.AddMinutes(-minutesAgo),
            };
            job.MoveTo(JobStatus.Screened);
            return job;
        }

        var scored = Screened("10", "Backend Developer", 2);
        var quick = Screened("11", "Data Analyst", 1);
        db.Jobs.AddRange(scored, quick);
        await db.SaveChangesAsync();

        var full = new FullScore(new ScoreBreakdown(90, 80, 70, 80), ["C# and .NET", "REST APIs", "Kuala Lumpur"], ["Kubernetes"], "claude-sonnet-5-5");
        db.JobScores.AddRange(
            JobScore.Quick(scored.Id, new QuickScore(85, "claude-haiku-5-5"), now),
            JobScore.Full(scored.Id, full, now),
            JobScore.Quick(quick.Id, new QuickScore(30, "claude-haiku-5-5"), now));
        scored.ApplyScoring(new ScoringDecision(JobStatus.Scored, full.Total));
        quick.ApplyScoring(new ScoringDecision(JobStatus.BelowThreshold, 30));
        await db.SaveChangesAsync();
        return (scored.Id, quick.Id);
    }

    [Fact]
    public async Task Lists_each_jobs_deciding_score_and_status()
    {
        await SeedScoredAsync();

        var jobs = (await _client.GetFromJsonAsync<List<JobEndpoints.JobListItem>>("/api/jobs", TestJson.Options))!;

        // Backend: 0.40 * 90 + 0.25 * 80 + 0.15 * 70 + 0.20 * 80 = 82.5, rounded to 83.
        Assert.Equal([("Data Analyst", JobStatus.BelowThreshold, (int?)30), ("Backend Developer", JobStatus.Scored, 83)],
            jobs.Select(job => (job.Title, job.Status, job.Score)));
    }

    [Fact]
    public async Task Shows_a_fully_scored_job_with_its_breakdown_matches_and_missing_skills()
    {
        var (scoredId, _) = await SeedScoredAsync();

        var detail = (await _client.GetFromJsonAsync<JobEndpoints.JobDetail>($"/api/jobs/{scoredId}", TestJson.Options))!;

        Assert.Equal("Backend Developer", detail.Job.Title);
        Assert.Equal(83, detail.Job.Score);
        Assert.Equal(85, detail.QuickScore);
        var full = detail.FullScore!;
        Assert.Equal(83, full.Total);
        Assert.Equal(new ScoreBreakdown(Skills: 90, Seniority: 80, Domain: 70, LocationSalary: 80), full.Breakdown);
        Assert.Equal(["C# and .NET", "REST APIs", "Kuala Lumpur"], full.TopMatches);
        Assert.Equal(["Kubernetes"], full.MissingSkills);
        Assert.Equal("claude-sonnet-5-5", full.Model);
    }

    [Fact]
    public async Task Shows_a_job_stopped_by_its_quick_score_without_a_full_score()
    {
        var (_, quickId) = await SeedScoredAsync();

        var detail = (await _client.GetFromJsonAsync<JobEndpoints.JobDetail>($"/api/jobs/{quickId}", TestJson.Options))!;

        Assert.Equal(JobStatus.BelowThreshold, detail.Job.Status);
        Assert.Equal(30, detail.QuickScore);
        Assert.Null(detail.FullScore);
    }

    [Fact]
    public async Task An_unknown_job_is_not_found()
    {
        var response = await _client.GetAsync("/api/jobs/999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
