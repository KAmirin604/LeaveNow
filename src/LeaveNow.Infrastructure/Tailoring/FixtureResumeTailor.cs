using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Tailoring;

namespace LeaveNow.Infrastructure.Tailoring;

public sealed class FixtureResumeTailor : IResumeTailor
{
    public Task<TailoredContent> TailorAsync(
        JobPosting job,
        ProfileData profile,
        FullScore? score,
        IReadOnlyList<string> unsupportedClaims,
        IReadOnlyList<string> notes,
        CancellationToken cancellationToken) =>
        Task.FromResult(new TailoredContent(
            profile.Summary,
            profile.Skills.Select(skill => skill.Name).ToList(),
            profile.Roles.Select((role, index) => new TailoredRole(
                index, role.Bullets.Select((bullet, source) => new TailoredBullet(bullet, [source])).ToList())).ToList(),
            profile.Projects.Select((project, index) => new TailoredProject(index, project.Description)).ToList(),
            Enumerable.Range(0, profile.Certifications.Count).ToList(),
            Enumerable.Range(0, profile.Achievements.Count).ToList(),
            $"""
            I would like to apply for the {job.Title} role at {job.Company}.

            My profile lists the skills and experience this role asks for.

            Thank you for considering my application.
            """));

    public Task<IReadOnlyList<string>> VerifyAsync(TailoredContent content, ProfileData profile, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);
}
