using System.Net;
using System.Net.Http.Json;
using LeaveNow.Api.Endpoints;
using LeaveNow.Core.Settings;

namespace LeaveNow.Api.Tests;

public sealed class SettingsEndpointsTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public SettingsEndpointsTests() => _client = _factory.CreateAppClient();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Preferences_start_with_defaults_and_save_normalized()
    {
        var defaults = await _client.GetFromJsonAsync<JobPreferences>("/api/preferences", TestJson.Options);
        Assert.True(defaults!.AllowRemote);
        Assert.Empty(defaults.ExcludedCompanies);

        defaults.ExcludedCompanies = ["Acme", " acme "];
        defaults.MinMonthlySalary = 8000;
        var response = await _client.PutAsJsonAsync("/api/preferences", defaults, TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = await _client.GetFromJsonAsync<JobPreferences>("/api/preferences", TestJson.Options);
        Assert.Equal(["Acme"], saved!.ExcludedCompanies);
        Assert.Equal(8000, saved.MinMonthlySalary);
    }

    [Fact]
    public async Task Preferences_can_be_saved_twice()
    {
        var prefs = new JobPreferences { NoticePeriod = "1 month" };
        await _client.PutAsJsonAsync("/api/preferences", prefs, TestJson.Options);
        prefs.NoticePeriod = "2 months";

        var response = await _client.PutAsJsonAsync("/api/preferences", prefs, TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = await _client.GetFromJsonAsync<JobPreferences>("/api/preferences", TestJson.Options);
        Assert.Equal("2 months", saved!.NoticePeriod);
    }

    [Fact]
    public async Task Preferences_reject_invalid_values()
    {
        var response = await _client.PutAsJsonAsync("/api/preferences",
            new JobPreferences { AllowOnSite = false, AllowHybrid = false, AllowRemote = false }, TestJson.Options);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Saved_searches_can_be_created_updated_and_deleted()
    {
        var created = await _client.PostAsJsonAsync("/api/searches",
            new SavedSearchEndpoints.SavedSearchRequest(" .NET developer ", "Kuala Lumpur", true, true, true), TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var search = await created.Content.ReadFromJsonAsync<SavedSearch>(TestJson.Options);
        Assert.Equal(".NET developer", search!.Keywords);

        var updated = await _client.PutAsJsonAsync($"/api/searches/{search.Id}",
            new SavedSearchEndpoints.SavedSearchRequest("React developer", "Remote", false, true, false), TestJson.Options);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var list = await _client.GetFromJsonAsync<List<SavedSearch>>("/api/searches", TestJson.Options);
        var only = Assert.Single(list!);
        Assert.Equal("React developer", only.Keywords);
        Assert.False(only.IncludeLinkedIn);
        Assert.False(only.Enabled);

        var deleted = await _client.DeleteAsync($"/api/searches/{search.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty((await _client.GetFromJsonAsync<List<SavedSearch>>("/api/searches", TestJson.Options))!);
    }

    [Fact]
    public async Task Saved_search_requires_a_site_and_404s_when_missing()
    {
        var invalid = await _client.PostAsJsonAsync("/api/searches",
            new SavedSearchEndpoints.SavedSearchRequest("React", "", false, false, true), TestJson.Options);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var missing = await _client.PutAsJsonAsync("/api/searches/999",
            new SavedSearchEndpoints.SavedSearchRequest("React", "", true, true, true), TestJson.Options);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync("/api/searches/999")).StatusCode);
    }

    [Fact]
    public async Task Answers_are_created_from_settings_and_duplicates_are_rejected()
    {
        var created = await _client.PostAsJsonAsync("/api/answers",
            new AnswerBankEndpoints.AnswerRequest("Notice period?", "1 month"), TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var entry = await created.Content.ReadFromJsonAsync<AnswerBankEntry>(TestJson.Options);
        Assert.Equal("notice period", entry!.NormalizedQuestion);
        Assert.Equal(AnswerSource.Settings, entry.Source);

        var duplicate = await _client.PostAsJsonAsync("/api/answers",
            new AnswerBankEndpoints.AnswerRequest("NOTICE PERIOD *", "2 months"), TestJson.Options);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task Answers_can_be_updated_and_deleted()
    {
        var created = await _client.PostAsJsonAsync("/api/answers",
            new AnswerBankEndpoints.AnswerRequest("Expected salary", "MYR 9,000"), TestJson.Options);
        var entry = await created.Content.ReadFromJsonAsync<AnswerBankEntry>(TestJson.Options);

        var updated = await _client.PutAsJsonAsync($"/api/answers/{entry!.Id}",
            new AnswerBankEndpoints.AnswerRequest("Expected salary", "MYR 10,000"), TestJson.Options);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var list = await _client.GetFromJsonAsync<List<AnswerBankEntry>>("/api/answers", TestJson.Options);
        Assert.Equal("MYR 10,000", Assert.Single(list!).Answer);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/answers/{entry.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PutAsJsonAsync($"/api/answers/{entry.Id}",
            new AnswerBankEndpoints.AnswerRequest("Expected salary", "x"), TestJson.Options)).StatusCode);
    }

    [Fact]
    public async Task Answers_require_question_and_answer()
    {
        var response = await _client.PostAsJsonAsync("/api/answers",
            new AnswerBankEndpoints.AnswerRequest("", ""), TestJson.Options);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
