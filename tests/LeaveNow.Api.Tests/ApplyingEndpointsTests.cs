using System.Net;
using System.Net.Http.Json;
using LeaveNow.Api.Endpoints;
using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Screening;
using LeaveNow.Core.Settings;
using LeaveNow.Infrastructure.Applying;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LeaveNow.Api.Tests;

public sealed class ApplyingEndpointsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public ApplyingEndpointsTests() => _client = _factory.CreateAppClient();

    public void Dispose() => _factory.Dispose();

    private async Task<int> AddTailoredJobAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LeaveNowDbContext>();
        var job = new JobPosting { ExternalId = "li-1", Title = "Data Analyst", Company = "Umbrella", Url = "https://jobs.example/1" };
        job.ApplyScreening(ScreeningResult.Pass);
        job.ApplyScoring(new ScoringDecision(JobStatus.BelowThreshold, 30));
        job.MoveTo(JobStatus.Approved);
        job.MoveTo(JobStatus.Tailored);
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        return job.Id;
    }

    private async Task<ApplicationAttempt> AddAttemptAsync(int jobId, ApplyOutcome outcome)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LeaveNowDbContext>();
        var attempt = ApplicationAttempt.Start(jobId, dryRun: outcome == ApplyOutcome.DryRun, Now);
        attempt.Finish(outcome, Now.AddMinutes(1));
        db.ApplicationAttempts.Add(attempt);
        await db.SaveChangesAsync();
        attempt.ScreenshotPath = Path.Combine(_factory.DataDirectory, "screenshots", $"{jobId}-{attempt.Id}.png");
        Directory.CreateDirectory(Path.GetDirectoryName(attempt.ScreenshotPath)!);
        await File.WriteAllBytesAsync(attempt.ScreenshotPath, [0x89, 0x50, 0x4E, 0x47]);
        await db.SaveChangesAsync();
        return attempt;
    }

    private async Task<List<SiteEndpoints.SiteResponse>> SitesAsync() =>
        (await _client.GetFromJsonAsync<List<SiteEndpoints.SiteResponse>>("/api/sites", TestJson.Options))!;

    [Fact]
    public async Task Turning_dry_run_off_saves_it_and_queues_an_apply_tick()
    {
        var response = await _client.PutAsJsonAsync("/api/sites/linkedin/dry-run", new SiteEndpoints.DryRunRequest(false), TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await response.Content.ReadFromJsonAsync<SiteEndpoints.SiteResponse>(TestJson.Options))!.DryRunOnly);
        var sites = await SitesAsync();
        Assert.Equal([false, true], sites.Select(s => s.DryRunOnly));
        Assert.Single(_factory.Jobs.Created, job => job.Type == typeof(ApplyJobs));

        await _client.PutAsJsonAsync("/api/sites/linkedin/dry-run", new SiteEndpoints.DryRunRequest(true), TestJson.Options);
        Assert.True((await SitesAsync())[0].DryRunOnly);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PutAsJsonAsync("/api/sites/indeed/dry-run", new SiteEndpoints.DryRunRequest(false), TestJson.Options)).StatusCode);
    }

    [Fact]
    public async Task A_jobs_attempts_link_their_screenshot_and_the_site_shows_its_latest_dry_runs()
    {
        var jobId = await AddTailoredJobAsync();
        var dryRun = await AddAttemptAsync(jobId, ApplyOutcome.DryRun);
        var failed = await AddAttemptAsync(jobId, ApplyOutcome.Failed);

        var detail = (await _client.GetFromJsonAsync<JobEndpoints.JobDetail>($"/api/jobs/{jobId}", TestJson.Options))!;

        Assert.Equal([failed.Id, dryRun.Id], detail.Attempts.Select(a => a.Id));
        Assert.Equal((ApplyOutcome.DryRun, true), (detail.Attempts[1].Outcome, detail.Attempts[1].DryRun));
        var screenshot = await _client.GetAsync(detail.Attempts[1].ScreenshotUrl);
        Assert.Equal(HttpStatusCode.OK, screenshot.StatusCode);
        Assert.Equal("image/png", screenshot.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/attempts/999/screenshot")).StatusCode);

        var shot = Assert.Single((await SitesAsync())[0].LatestDryRuns);
        Assert.Equal((dryRun.Id, jobId, "Data Analyst", $"/api/attempts/{dryRun.Id}/screenshot"), (shot.AttemptId, shot.JobId, shot.JobTitle, shot.ScreenshotUrl));
    }

    [Fact]
    public async Task Answering_an_open_question_in_the_dashboard_stores_it_in_the_bank_and_queues_a_tick()
    {
        var jobId = await AddTailoredJobAsync();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LeaveNowDbContext>();
            var field = new FormField { Id = "source", Label = "How did you hear about this job?", Kind = FieldKind.Select, Required = true, Options = ["LinkedIn", "A friend"] };
            db.PendingQuestions.Add(PendingQuestion.Ask(jobId, field, Now));
            await db.SaveChangesAsync();
        }

        var open = Assert.Single((await _client.GetFromJsonAsync<List<ApplyingEndpoints.QuestionItem>>("/api/questions", TestJson.Options))!);
        Assert.Equal(("Data Analyst", FieldKind.Select), (open.JobTitle, open.Kind));
        Assert.Equal(["LinkedIn", "A friend"], open.Options);

        var wrong = await _client.PostAsJsonAsync($"/api/questions/{open.Id}/answer", new ApplyingEndpoints.AnswerRequest("A recruiter"), TestJson.Options);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);

        var response = await _client.PostAsJsonAsync($"/api/questions/{open.Id}/answer", new ApplyingEndpoints.AnswerRequest("a friend"), TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("A friend", (await response.Content.ReadFromJsonAsync<ApplyingEndpoints.AnswerResponse>(TestJson.Options))!.Answer);
        Assert.Empty((await _client.GetFromJsonAsync<List<ApplyingEndpoints.QuestionItem>>("/api/questions", TestJson.Options))!);
        var entry = Assert.Single((await _client.GetFromJsonAsync<List<AnswerBankEntry>>("/api/answers", TestJson.Options))!);
        Assert.Equal(("How did you hear about this job?", "A friend", AnswerSource.Settings), (entry.Question, entry.Answer, entry.Source));
        Assert.Single(_factory.Jobs.Created, job => job.Type == typeof(ApplyJobs));

        var again = await _client.PostAsJsonAsync($"/api/questions/{open.Id}/answer", new ApplyingEndpoints.AnswerRequest("LinkedIn"), TestJson.Options);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }
}
