using LeaveNow.Core.Profiles;

namespace LeaveNow.Api.Tests;

public sealed class FakeResumeParser : IResumeParser
{
    public ProfileData Result { get; set; } = new()
    {
        Contact = new ContactInfo { FullName = "Aisha Rahman", Email = "aisha@example.com" },
        Skills = [new Skill("C#"), new Skill("React")],
    };

    public Exception? Error { get; set; }

    public Task<ProfileData> ParseAsync(byte[] pdf, CancellationToken cancellationToken) =>
        Error is null ? Task.FromResult(Result) : Task.FromException<ProfileData>(Error);
}
