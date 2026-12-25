using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LeaveNow.Api.Endpoints;
using LeaveNow.Core.Profiles;
using Microsoft.AspNetCore.Mvc;

namespace LeaveNow.Api.Tests;

public sealed class ProfileEndpointsTests : IDisposable
{
    private readonly ApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private static MultipartFormDataContent PdfUpload(string fileName = "resume.pdf", int size = 1024)
    {
        var file = new ByteArrayContent(new byte[size]);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent { { file, "file", fileName } };
    }

    [Fact]
    public async Task Get_returns_404_before_a_profile_exists()
    {
        var response = await _factory.CreateAppClient().GetAsync("/api/profile");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Upload_parses_the_resume_saves_the_file_and_returns_the_profile()
    {
        var client = _factory.CreateAppClient();

        var response = await client.PostAsync("/api/profile/resume", PdfUpload());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ProfileEndpoints.ProfileResponse>(TestJson.Options);
        Assert.Equal("Aisha Rahman", body!.Data.Contact.FullName);
        Assert.True(body.HasResume);
        Assert.True(File.Exists(Path.Combine(_factory.DataDirectory, "resumes", "original.pdf")));

        var reloaded = await client.GetFromJsonAsync<ProfileEndpoints.ProfileResponse>("/api/profile", TestJson.Options);
        Assert.Equal([new Skill("C#"), new Skill("React")], reloaded!.Data.Skills);
    }

    [Fact]
    public async Task Upload_onto_an_edited_profile_merges_and_keeps_the_edits()
    {
        var client = _factory.CreateAppClient();
        var edited = new ProfileData
        {
            Contact = new ContactInfo { FullName = "Aisha R. (edited)" },
            Skills = [new Skill("C#", 6, SkillLevel.Expert)],
            Roles = [new WorkRole { Title = "Engineer", Company = "Acme", Bullets = ["My edited bullet"] }],
        };
        await client.PutAsJsonAsync("/api/profile", edited, TestJson.Options);
        _factory.ResumeParser.Result = new ProfileData
        {
            Contact = new ContactInfo { FullName = "Aisha Rahman", Email = "aisha@example.com" },
            Skills = [new Skill("c#"), new Skill("React")],
            Roles =
            [
                new WorkRole { Title = "engineer", Company = "ACME", Bullets = ["My edited bullet", "Shipped the parser"] },
                new WorkRole { Title = "Intern", Company = "Beta" },
            ],
        };

        var response = await client.PostAsync("/api/profile/resume", PdfUpload());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<ProfileEndpoints.ProfileResponse>(TestJson.Options))!;
        Assert.Equal("Aisha R. (edited)", body.Data.Contact.FullName);
        Assert.Equal("aisha@example.com", body.Data.Contact.Email);
        Assert.Equal([new Skill("C#", 6, SkillLevel.Expert), new Skill("React")], body.Data.Skills);
        Assert.Equal(["My edited bullet", "Shipped the parser"], body.Data.Roles[0].Bullets);
        Assert.Equal("Intern", body.Data.Roles[1].Title);
        Assert.Contains("Role: Intern at Beta", body.Added);
        Assert.Contains("Skill: React", body.Added);

        var reloaded = await client.GetFromJsonAsync<ProfileEndpoints.ProfileResponse>("/api/profile", TestJson.Options);
        Assert.Equal(2, reloaded!.Data.Roles.Count);
        Assert.Empty(reloaded.Added);
    }

    [Fact]
    public async Task Clear_keeps_original_pdf_and_next_upload_starts_empty()
    {
        var client = _factory.CreateAppClient();
        (await client.PostAsync("/api/profile/resume", PdfUpload())).EnsureSuccessStatusCode();
        var path = Path.Combine(_factory.DataDirectory, "resumes", "original.pdf");
        var original = await File.ReadAllBytesAsync(path);

        Assert.Equal(HttpStatusCode.Forbidden, (await _factory.CreateClient().DeleteAsync("/api/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/profile")).StatusCode);
        Assert.Equal(original, await File.ReadAllBytesAsync(path));

        _factory.ResumeParser.Result = new ProfileData { Contact = new ContactInfo { FullName = "New name" } };
        (await client.PostAsync("/api/profile/resume", PdfUpload())).EnsureSuccessStatusCode();
        var saved = await client.GetFromJsonAsync<ProfileEndpoints.ProfileResponse>("/api/profile", TestJson.Options);
        Assert.Equal("New name", saved!.Data.Contact.FullName);
        Assert.Empty(saved.Data.Skills);
    }

    [Fact]
    public async Task Upload_rejects_files_that_are_not_pdfs()
    {
        var response = await _factory.CreateAppClient().PostAsync("/api/profile/resume", PdfUpload("resume.docx"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Upload_rejects_files_over_5_mb()
    {
        var response = await _factory.CreateAppClient().PostAsync("/api/profile/resume", PdfUpload(size: 5 * 1024 * 1024 + 1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Upload_returns_422_with_the_parser_message_when_parsing_fails()
    {
        _factory.ResumeParser.Error = new ResumeParseException("No text found in the PDF.");

        var response = await _factory.CreateAppClient().PostAsync("/api/profile/resume", PdfUpload());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(TestJson.Options);
        Assert.Equal("No text found in the PDF.", problem!.Detail);
    }

    [Fact]
    public async Task Put_saves_edits()
    {
        var client = _factory.CreateAppClient();
        var edited = new ProfileData { Contact = new ContactInfo { FullName = "Aisha Rahman" }, Summary = "Backend engineer." };

        var response = await client.PutAsJsonAsync("/api/profile", edited, TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reloaded = await client.GetFromJsonAsync<ProfileEndpoints.ProfileResponse>("/api/profile", TestJson.Options);
        Assert.Equal("Backend engineer.", reloaded!.Data.Summary);
        Assert.False(reloaded.HasResume);
    }

    [Fact]
    public async Task Put_saves_achievements()
    {
        var client = _factory.CreateAppClient();
        var edited = new ProfileData
        {
            Contact = new ContactInfo { FullName = "Aisha Rahman" },
            Achievements = ["Represented Malaysia in League of Legends at the Asian Games"],
        };

        var response = await client.PutAsJsonAsync("/api/profile", edited, TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reloaded = await client.GetFromJsonAsync<ProfileEndpoints.ProfileResponse>("/api/profile", TestJson.Options);
        Assert.Equal(["Represented Malaysia in League of Legends at the Asian Games"], reloaded!.Data.Achievements);
    }

    [Fact]
    public async Task Put_rejects_a_profile_without_a_name()
    {
        var response = await _factory.CreateAppClient().PutAsJsonAsync("/api/profile", new ProfileData(), TestJson.Options);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(TestJson.Options);
        Assert.Contains("contact.fullName", problem!.Errors.Keys);
    }

    [Fact]
    public async Task Changes_without_the_app_header_are_forbidden()
    {
        var response = await _factory.CreateClient().PostAsync("/api/profile/resume", PdfUpload());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
