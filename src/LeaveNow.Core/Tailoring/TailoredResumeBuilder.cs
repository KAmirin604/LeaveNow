using LeaveNow.Core.Profiles;
using LeaveNow.Core.Text;

namespace LeaveNow.Core.Tailoring;

/// <summary>Claude's content points at something the profile doesn't have. The content can't be used.</summary>
public sealed class TailoringException(string message) : Exception(message);

/// <summary>One line Claude wrote, with the profile facts it claims to rest on, for the verifier to check.</summary>
public sealed record ClaimToCheck(string Text, IReadOnlyList<string> Facts);

/// <summary>
/// Turns Claude's choices into the finished resume (decision 3). Every hard fact is copied from the profile, whatever
/// the content says, so Claude can reword and reorder but can't change a company, a title, a date or a qualification,
/// and can't add a skill.
/// </summary>
public static class TailoredResumeBuilder
{
    /// <exception cref="TailoringException">An index or a citation points outside the profile.</exception>
    public static ResumeDocument Build(TailoredContent content, ProfileData profile)
    {
        var skills = SkillGroups(content.Skills, profile.Skills);

        RequireDistinct(content.Roles.Select(r => r.RoleIndex), "role");
        var roles = content.Roles
            .Select(chosen =>
            {
                var role = At(profile.Roles, chosen.RoleIndex, "role");
                foreach (var bullet in chosen.Bullets)
                {
                    if (bullet.Sources.Count == 0)
                    {
                        throw new TailoringException($"A bullet for role {chosen.RoleIndex} cites no profile bullet: \"{bullet.Text}\".");
                    }

                    foreach (var source in bullet.Sources)
                    {
                        At(role.Bullets, source, $"bullet of role {chosen.RoleIndex}");
                    }
                }

                return new ResumeRole(role.Title, role.Company, role.Location, role.StartDate, role.EndDate,
                    chosen.Bullets.Select(b => b.Text.Trim()).Where(t => t.Length > 0).ToList());
            })
            .OrderByDescending(role => role.SortKey)
            .ToList();

        RequireDistinct(content.Projects.Select(p => p.ProjectIndex), "project");
        var reworded = content.Projects
            .Select(chosen =>
            {
                var project = At(profile.Projects, chosen.ProjectIndex, "project");
                return new ResumeProject(project.Name, project.Organization.Trim(), chosen.Description.Trim(), project.Technologies, project.Url);
            });
        var leftOut = profile.Projects
            .Where((_, index) => content.Projects.All(chosen => chosen.ProjectIndex != index))
            .Select(project => new ResumeProject(project.Name, project.Organization.Trim(), project.Description.Trim(), project.Technologies, project.Url));
        var projects = reworded.Concat(leftOut).OrderBy(project => project.IsWork ? 0 : 1).ToList();

        // Achievements are few and short, and the user wants each one on every resume, such as a scholarship that
        // matches no particular job; Claude's pick is only checked, not followed.
        Pick(profile.Achievements, content.Achievements, "achievement");

        return new ResumeDocument(
            profile.Contact,
            content.Summary.Trim(),
            skills,
            roles,
            projects,
            profile.Education,
            Pick(profile.Certifications, content.Certifications, "certification"),
            profile.Achievements
                .Where(achievement => !string.IsNullOrWhiteSpace(achievement) && !projects.Any(project => Repeats(achievement, project)))
                .Select(achievement => achievement.Trim())
                .ToList(),
            profile.Languages);
    }

    private static List<SkillGroup> SkillGroups(List<string> chosen, List<Skill> profileSkills)
    {
        var byName = profileSkills
            .Where(s => !string.IsNullOrWhiteSpace(s.Name))
            .GroupBy(s => WordText.Normalize(s.Name))
            .ToDictionary(g => g.Key, g => g.First());
        var groupOrder = profileSkills.Select(s => s.Group.Trim()).Where(g => g.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        return chosen
            .Select(name => byName.GetValueOrDefault(WordText.Normalize(name)))
            .OfType<Skill>()
            .Distinct()
            .GroupBy(s => groupOrder.FindIndex(g => g.Equals(s.Group.Trim(), StringComparison.OrdinalIgnoreCase)))
            .OrderBy(g => g.Key < 0 ? int.MaxValue : g.Key)
            .Select(g => new SkillGroup(g.Key < 0 ? "" : groupOrder[g.Key], g.Select(s => s.Name).ToList()))
            .ToList();
    }

    private static bool Repeats(string achievement, ResumeProject project)
    {
        var title = WordText.Normalize(project.Title);
        var text = WordText.Normalize(achievement);
        return title.Length > 0 && (text == title || text.StartsWith(title + " ", StringComparison.Ordinal));
    }

    /// <summary>
    /// The lines Claude wrote, each with what it may rest on: a bullet with the profile bullets it cites, a project
    /// description with the project as the profile has it, and the summary and each cover letter paragraph with the
    /// whole profile.
    /// </summary>
    public static IReadOnlyList<ClaimToCheck> Claims(TailoredContent content, ProfileData profile)
    {
        Build(content, profile);
        var claims = new List<ClaimToCheck>();
        if (!string.IsNullOrWhiteSpace(content.Summary))
        {
            claims.Add(new ClaimToCheck(content.Summary.Trim(), ["The whole profile, given separately."]));
        }

        foreach (var chosen in content.Roles)
        {
            var role = profile.Roles[chosen.RoleIndex];
            foreach (var bullet in chosen.Bullets)
            {
                claims.Add(new ClaimToCheck(
                    bullet.Text.Trim(),
                    [$"Role: {role.Title} at {role.Company}, {role.StartDate} to {role.EndDate}", .. bullet.Sources.Select(i => role.Bullets[i])]));
            }
        }

        foreach (var chosen in content.Projects)
        {
            var project = profile.Projects[chosen.ProjectIndex];
            claims.Add(new ClaimToCheck(
                chosen.Description.Trim(),
                [
                    $"Project: {project.Name}",
                    project.Organization.Trim().Length > 0 ? $"Delivered at work for {project.Organization.Trim()}" : "Personal project",
                    project.Description,
                    $"Technologies: {string.Join(", ", project.Technologies)}",
                ]));
        }

        claims.AddRange(CoverLetter.ParagraphsOf(content.CoverLetter)
            .Select(paragraph => new ClaimToCheck(paragraph, ["Cover letter paragraph, check against the whole profile."])));
        return claims;
    }

    private static T At<T>(IReadOnlyList<T> items, int index, string what) =>
        index >= 0 && index < items.Count
            ? items[index]
            : throw new TailoringException($"There is no {what} {index} in the profile (it has {items.Count}).");

    private static List<string> Pick(List<string> items, List<int> indices, string what)
    {
        RequireDistinct(indices, what);
        return indices.Select(i => At(items, i, what)).ToList();
    }

    private static void RequireDistinct(IEnumerable<int> indices, string what)
    {
        if (indices.GroupBy(i => i).FirstOrDefault(g => g.Count() > 1) is { } repeated)
        {
            throw new TailoringException($"The content picks {what} {repeated.Key} more than once.");
        }
    }
}
