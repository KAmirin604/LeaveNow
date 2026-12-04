using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Tailoring;

namespace LeaveNow.Infrastructure.Tailoring;

/// <summary>
/// An <see cref="IResumeTailor"/> that never calls Claude, for verification runs (milestone 5 decision 9). It picks the
/// whole profile word for word, so its content is valid for whatever profile the run has, and the verifier passes it.
/// </summary>
public sealed class FixtureResumeTailor : IResumeTailor
{
    public Task<TailoredContent> TailorAsync(
        JobPosting job, ProfileData profile, FullScore? score, IReadOnlyList<string> unsupportedClaims, CancellationToken cancellationToken) =>
        Task.FromResult(new TailoredContent(
            profile.Summary,
            profile.Skills.Select(skill => skill.Name).ToList(),
            profile.Roles.Select((role, index) => new TailoredRole(
                index, role.Bullets.Select((bullet, source) => new TailoredBullet(bullet, [source])).ToList())).ToList(),
            profile.Projects.Select((project, index) => new TailoredProject(index, project.Description)).ToList(),
            Enumerable.Range(0, profile.Certifications.Count).ToList(),
            Enumerable.Range(0, profile.Achievements.Count).ToList()));

    public Task<IReadOnlyList<string>> VerifyAsync(TailoredContent content, ProfileData profile, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);
}
