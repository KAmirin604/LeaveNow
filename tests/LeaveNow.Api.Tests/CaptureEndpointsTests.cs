using System.Net;
using System.Net.Http.Json;
using LeaveNow.Api.Endpoints;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Infrastructure.Capture;
using Microsoft.AspNetCore.Mvc;

namespace LeaveNow.Api.Tests;

public sealed class CaptureEndpointsTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public CaptureEndpointsTests() => _client = _factory.CreateAppClient();

    public void Dispose() => _factory.Dispose();

    private Task SaveProfileAsync() =>
        _client.PutAsJsonAsync("/api/profile", new ProfileData { Contact = new ContactInfo { FullName = "Aisha Rahman" } }, TestJson.Options);

    private Task<HttpResponseMessage> CaptureAsync(string url) =>
        _client.PostAsJsonAsync("/api/dev/captures", new CaptureEndpoints.CaptureRequest(JobSource.LinkedIn, CaptureKind.SearchResults, url), TestJson.Options);

    [Fact]
    public async Task Queues_a_capture_of_a_page_on_the_site()
    {
        await SaveProfileAsync();

        var response = await CaptureAsync("https://www.linkedin.com/jobs/search/?keywords=dev");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var job = Assert.Single(_factory.Jobs.Created);
        Assert.Equal(typeof(CaptureJobs), job.Type);
        Assert.Equal(nameof(CaptureJobs.CaptureAsync), job.Method.Name);
        Assert.Equal("https://www.linkedin.com/jobs/search/?keywords=dev", job.Args[2]);
    }

    [Fact]
    public async Task Refuses_a_page_on_another_website()
    {
        await SaveProfileAsync();

        var response = await CaptureAsync("https://example.com/jobs");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("url", (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(TestJson.Options))!.Errors.Keys);
        Assert.Empty(_factory.Jobs.Created);
    }

    private Task<HttpResponseMessage> WalkAsync(string url) =>
        _client.PostAsJsonAsync("/api/dev/captures/walk", new CaptureEndpoints.WalkRequest(JobSource.JobStreet, url), TestJson.Options);

    [Fact]
    public async Task Opens_a_job_page_on_the_site_for_walking_its_apply_form()
    {
        await SaveProfileAsync();

        var response = await WalkAsync("https://my.jobstreet.com/job/12345");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var job = Assert.Single(_factory.Jobs.Created);
        Assert.Equal(nameof(CaptureJobs.WalkFormAsync), job.Method.Name);
        Assert.Equal(JobSource.JobStreet, job.Args[0]);
        Assert.Equal("https://my.jobstreet.com/job/12345", job.Args[1]);
    }

    [Fact]
    public async Task Refuses_to_walk_a_page_that_isnt_on_linkedin_or_jobstreet()
    {
        await SaveProfileAsync();

        var response = await WalkAsync("https://careers.example.com/apply/1");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("url", (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(TestJson.Options))!.Errors.Keys);
        Assert.Empty(_factory.Jobs.Created);
    }

    [Fact]
    public async Task Capturing_the_current_step_without_an_open_job_page_is_a_conflict()
    {
        var response = await _client.PostAsync("/api/dev/captures/current", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Needs_a_profile_to_scrub_with()
    {
        var response = await CaptureAsync("https://www.linkedin.com/jobs/search/?keywords=dev");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("profile", (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(TestJson.Options))!.Errors.Keys);
    }
}
