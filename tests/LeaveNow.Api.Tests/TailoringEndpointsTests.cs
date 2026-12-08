using System.Net;
using System.Net.Http.Json;
using LeaveNow.Api.Endpoints;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Screening;
using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Infrastructure.Tailoring;
using Microsoft.Extensions.DependencyInjection;

namespace LeaveNow.Api.Tests;

public sealed class TailoringEndpointsTests : IDisposable
{
    private static readonly string ScoresFile = WriteScores();
    private readonly ApiFactory _factory = new(new Dictionary<string, string?> { ["Claude:FixtureFile"] = ScoresFile });
    private readonly HttpClient _client;

    public TailoringEndpointsTests() => _client = _factory.CreateAppClient();

    public void Dispose() => _factory.Dispose();

    private static string WriteScores()
    {
        var path = Path.Combine(Path.GetTempPath(), $"leavenow-api-scores-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{}");
        return path;
    }

    private async Task<int> SeedAsync(JobStatus scoredAs)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LeaveNowDbContext>();
        db.Profiles.Add(new UserProfile
        {
            Data = new ProfileData
            {
                Contact = new ContactInfo { FullName = "Aisha Rahman" },
                Skills = [new Skill("C#", 6, SkillLevel.Expert)],
                Roles = [new WorkRole { Title = "Engineer", Company = "Initech", StartDate = "2021-03", EndDate = "Present", Bullets = ["Built a payments API"] }],
            },
        });
        var job = new JobPosting { ExternalId = "li-1", Title = "Platform Engineer", Company = "Hooli", Url = "https://jobs.example/1" };
        job.ApplyScreening(ScreeningResult.Pass);
        job.ApplyScoring(new ScoringDecision(scoredAs, 66));
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        return job.Id;
    }

    [Fact]
    public async Task Approving_a_below_threshold_job_queues_tailoring_and_then_serves_its_pdf()
    {
        var jobId = await SeedAsync(JobStatus.BelowThreshold);

        var response = await _client.PostAsync($"/api/jobs/{jobId}/approve", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JobStatus.Approved, (await response.Content.ReadFromJsonAsync<JobEndpoints.JobListItem>(TestJson.Options))!.Status);
        var queued = Assert.Single(_factory.Jobs.Created, job => job.Type == typeof(TailoringJobs));
        Assert.Equal(jobId, queued.Args[0]);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/jobs/{jobId}/resume")).StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<TailoringJobs>().TailorAsync(jobId, CancellationToken.None);
        }

        var job = (await _client.GetFromJsonAsync<JobEndpoints.JobDetail>($"/api/jobs/{jobId}", TestJson.Options))!;
        Assert.Equal(JobStatus.Tailored, job.Job.Status);
        var pdf = await _client.GetAsync($"/api/jobs/{jobId}/resume");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));
    }

    [Fact]
    public async Task Rendering_again_rebuilds_the_pdf_from_the_stored_content_and_the_current_profile()
    {
        var jobId = await SeedAsync(JobStatus.BelowThreshold);
        await _client.PostAsync($"/api/jobs/{jobId}/approve", null);
        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<TailoringJobs>().TailorAsync(jobId, CancellationToken.None);
            var db = scope.ServiceProvider.GetRequiredService<LeaveNowDbContext>();
            var profile = db.Profiles.Single();
            profile.Data = profile.Data with
            {
                Contact = new ContactInfo { FullName = "Aisha Hana Rahman" },
                Skills = [new Skill("C#", 6, SkillLevel.Expert, "Backend")],
            };
            await db.SaveChangesAsync();
        }
        var tailorRequests = _factory.Jobs.Created.Count;

        var response = await _client.PostAsync($"/api/jobs/{jobId}/resume/render", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var pdf = await _client.GetByteArrayAsync($"/api/jobs/{jobId}/resume");
        Assert.Contains("Backend: C#", LeaveNow.Infrastructure.Resumes.PdfText.Extract(pdf));
        Assert.Equal(tailorRequests, _factory.Jobs.Created.Count);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LeaveNowDbContext>();
            var coverLetterPath = db.TailoredResumes.Single(r => r.JobPostingId == jobId).CoverLetterPdfPath!;
            var letter = System.Text.RegularExpressions.Regex.Replace(
                LeaveNow.Infrastructure.Resumes.PdfText.Extract(await File.ReadAllBytesAsync(coverLetterPath)), @"\s+", " ");
            Assert.Contains("Platform Engineer role at Hooli", letter);
            Assert.Contains("Aisha Hana Rahman", letter);
        }
    }

    [Fact]
    public async Task Rendering_again_needs_a_tailored_job()
    {
        var jobId = await SeedAsync(JobStatus.BelowThreshold);

        Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsync($"/api/jobs/{jobId}/resume/render", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"/api/jobs/{jobId + 1000}/resume/render", null)).StatusCode);
    }

    [Fact]
    public async Task A_scored_job_not_yet_sent_cannot_be_approved()
    {
        var jobId = await SeedAsync(JobStatus.Scored);

        var response = await _client.PostAsync($"/api/jobs/{jobId}/approve", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.DoesNotContain(_factory.Jobs.Created, job => job.Type == typeof(TailoringJobs));
    }
}
