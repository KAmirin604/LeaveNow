using System.Text.Json;
using LeaveNow.Core.Profiles;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Resumes;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Resumes;

public class ClaudeResumeParserTests
{
    private const string ValidReply = """
        {
          "contact": { "fullName": "Aisha Rahman", "email": "aisha@example.com", "phone": "+60 12-345 6789", "location": "Kuala Lumpur", "linkedInUrl": "" },
          "summary": "",
          "skills": ["C#", ".NET", "React", "SQL Server"],
          "roles": [{
            "title": "Senior Software Engineer", "company": "Acme Sdn Bhd", "location": "", "startDate": "2021-03", "endDate": "Present",
            "bullets": ["Built a payments API in ASP.NET Core serving 2 million requests a day", "Led a team of four engineers"]
          }],
          "education": [],
          "projects": [],
          "certifications": [],
          "achievements": ["Represented Malaysia in League of Legends at the Asian Games"]
        }
        """;

    private static ClaudeResumeParser Parser(FakeClaudeJsonClient claude) =>
        new(claude, MsOptions.Create(new ClaudeOptions { WritingModel = "test-writing-model" }));

    private static readonly byte[] ResumePdf = TestPdfs.WithLines(TestPdfs.SampleResume);

    [Fact]
    public async Task Maps_claudes_reply_to_profile_data()
    {
        var profile = await Parser(new FakeClaudeJsonClient(ValidReply)).ParseAsync(ResumePdf, CancellationToken.None);

        Assert.Equal("Aisha Rahman", profile.Contact.FullName);
        Assert.Equal(["C#", ".NET", "React", "SQL Server"], profile.Skills);
        var role = Assert.Single(profile.Roles);
        Assert.Equal("Present", role.EndDate);
        Assert.Equal(2, role.Bullets.Count);
        Assert.Equal(["Represented Malaysia in League of Legends at the Asian Games"], profile.Achievements);
    }

    [Fact]
    public async Task Sends_the_resume_text_with_the_writing_model_and_schema()
    {
        var claude = new FakeClaudeJsonClient(ValidReply);

        await Parser(claude).ParseAsync(ResumePdf, CancellationToken.None);

        var request = Assert.Single(claude.Requests);
        Assert.Equal("test-writing-model", request.Model);
        Assert.Contains("Led a team of four engineers", request.UserMessage);
        Assert.Equal(ResumePrompts.System, request.SystemPrompt);
        Assert.Equal(ResumePrompts.Schema, request.JsonSchema);
    }

    [Fact]
    public async Task Retries_once_when_the_reply_is_not_valid_json()
    {
        var claude = new FakeClaudeJsonClient("not json", ValidReply);

        var profile = await Parser(claude).ParseAsync(ResumePdf, CancellationToken.None);

        Assert.Equal(2, claude.Requests.Count);
        Assert.Equal("Aisha Rahman", profile.Contact.FullName);
    }

    [Fact]
    public async Task Gives_up_after_two_invalid_replies()
    {
        var claude = new FakeClaudeJsonClient("not json", "{ also not");

        await Assert.ThrowsAsync<ResumeParseException>(() => Parser(claude).ParseAsync(ResumePdf, CancellationToken.None));
        Assert.Equal(2, claude.Requests.Count);
    }

    [Fact]
    public async Task Does_not_call_claude_when_the_pdf_has_no_text()
    {
        var claude = new FakeClaudeJsonClient();

        await Assert.ThrowsAsync<ResumeParseException>(() => Parser(claude).ParseAsync(TestPdfs.Blank(), CancellationToken.None));
        Assert.Empty(claude.Requests);
    }

    [Fact]
    public void Schema_requires_exactly_the_fields_ProfileData_serializes()
    {
        var sample = JsonSerializer.SerializeToElement(
            new ProfileData { Roles = [new()], Education = [new()], Projects = [new()] },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var schema = JsonDocument.Parse(ResumePrompts.Schema);

        AssertSameShape(schema.RootElement, sample, "$");
    }

    private static void AssertSameShape(JsonElement schema, JsonElement sample, string path)
    {
        switch (schema.GetProperty("type").GetString())
        {
            case "object":
                var expected = sample.EnumerateObject().Select(p => p.Name).Order().ToArray();
                var required = schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).Order().ToArray();
                Assert.True(expected.SequenceEqual(required),
                    $"{path}: schema requires [{string.Join(", ", required)}] but ProfileData has [{string.Join(", ", expected)}]");
                Assert.False(schema.GetProperty("additionalProperties").GetBoolean(), $"{path}: additionalProperties must be false");
                foreach (var property in sample.EnumerateObject())
                {
                    AssertSameShape(schema.GetProperty("properties").GetProperty(property.Name), property.Value, $"{path}.{property.Name}");
                }
                break;
            case "array":
                if (sample.GetArrayLength() > 0)
                {
                    AssertSameShape(schema.GetProperty("items"), sample[0], $"{path}[0]");
                }
                break;
        }
    }
}
