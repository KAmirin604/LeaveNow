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
        var omitted = profile.Roles.Select((role, index) => (role, index))
            .Where(entry => entry.role.Bullets.Any(ResumeFormatting.HasStyle)
                && content.Roles.All(r => r.RoleIndex != entry.index))
            .Select(entry => new TailoredRole(entry.index, []));
        var roles = content.Roles.Concat(omitted)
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

                var bullets = RoleBullets(role, chosen).ToList();
                return new ResumeRole(role.Title, role.Company, role.Location, role.StartDate, role.EndDate,
                    bullets.Select(b => b.Text).ToList())
                {
                    Emphasized = bullets.Where(b => b.Sources.Any(i => ResumeFormatting.HasStyle(role.Bullets[i])))
                        .Select(b => b.Text).ToHashSet(),
                };
            })
            .OrderByDescending(role => role.SortKey)
            .ToList();

        RequireDistinct(content.Projects.Select(p => p.ProjectIndex), "project");
        var reworded = content.Projects
            .Select(chosen =>
            {
                var project = At(profile.Projects, chosen.ProjectIndex, "project");
                return Project(project, RewritePoints(project.Description, chosen.Description));
            });
        var leftOut = profile.Projects
            .Where((_, index) => content.Projects.All(chosen => chosen.ProjectIndex != index))
            .Select(project => Project(project, project.Description.Trim()));
        var projects = reworded.Concat(leftOut).OrderBy(project => project.IsWork ? 0 : 1).ToList();

        // Keep projects in the same named group together even when Claude ranks them apart.
        if (projects.Any(p => p.Subheading.Length > 0))
            projects = projects.GroupBy(p => p.Subheading, StringComparer.OrdinalIgnoreCase).SelectMany(g => g).ToList();

        // Achievements are few and short, and the user wants each one on every resume, such as a scholarship that
        // matches no particular job; Claude's pick is only checked, not followed.
        Pick(profile.Achievements, content.Achievements, "achievement");

        return new ResumeDocument(
            profile.Contact,
            ResumeFormatting.Preserve(profile.Summary, content.Summary),
            skills,
            roles,
            projects,
            profile.Education,
            Pick(profile.Certifications, content.Certifications, "certification")
                .Concat(profile.Certifications.Where(ResumeFormatting.HasStyle)).Distinct().ToList(),
            profile.Achievements
                .Where(achievement => !string.IsNullOrWhiteSpace(achievement))
                .Where(achievement => ResumeFormatting.HasStyle(achievement)
                    || achievement.StartsWith("## ", StringComparison.Ordinal)
                    || !projects.Any(project => Repeats(achievement, project)))
                .Select(achievement => achievement.Trim())
                .ToList(),
            profile.Languages)
        {
            Activities = profile.Activities.Where(a => !string.IsNullOrWhiteSpace(a)).ToList(),
        };
    }

    private static ResumeProject Project(ProjectEntry project, string description) =>
        new(project.Name, project.Organization.Trim(), description, project.Technologies, project.Url)
        {
            Subheading = project.Subheading.Trim(),
        };

    private static IEnumerable<TailoredBullet> RoleBullets(WorkRole role, TailoredRole chosen)
    {
        var shown = new HashSet<int>();
        foreach (var bullet in chosen.Bullets)
        {
            var sources = bullet.Sources.Select(i => role.Bullets[i]).ToList();
            if (sources.Any(ResumeFormatting.HasStyle))
            {
                // A merged rewrite cannot safely place emphasis from multiple sources.
                foreach (var index in bullet.Sources.Where(shown.Add))
                {
                    var text = sources.Count == 1 ? RewritePoints(role.Bullets[index], bullet.Text) : role.Bullets[index];
                    yield return new TailoredBullet(text, [index]);
                }
            }
            else if (!string.IsNullOrWhiteSpace(bullet.Text)) yield return bullet with { Text = bullet.Text.Trim() };
        }
        for (var i = 0; i < role.Bullets.Count; i++)
            if (!shown.Contains(i) && ResumeFormatting.HasStyle(role.Bullets[i])) yield return new TailoredBullet(role.Bullets[i], [i]);
    }

    private static string RewritePoints(string original, string tailored)
    {
        var source = original.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (source.Length <= 1) return ResumeFormatting.Preserve(original, tailored);

        // Don't guess which point a rewritten detail belongs to if the model collapsed rows.
        var lines = tailored.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != source.Length) return original.Trim();
        for (var i = 0; i < lines.Length; i++)
        {
            var text = lines[i].TrimStart('•', '○').TrimStart();
            if (text.Length == 0) return original.Trim();
            text = ResumeFormatting.Preserve(source[i].TrimStart('•', '○').TrimStart(), text);
            lines[i] = i == 0 ? text : (source[i].StartsWith('•') ? "• " : "○ ") + text;
        }
        return string.Join('\n', lines);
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
        var text = WordText.Normalize(ResumeFormatting.Plain(achievement));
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
            claims.Add(new ClaimToCheck(ResumeFormatting.Preserve(profile.Summary, content.Summary), ["The whole profile, given separately."]));
        }

        foreach (var chosen in content.Roles)
        {
            var role = profile.Roles[chosen.RoleIndex];
            foreach (var bullet in RoleBullets(role, chosen))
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
                RewritePoints(project.Description, chosen.Description),
                [
                    $"Project: {project.Name}",
                    project.Organization.Trim().Length > 0 ? $"Delivered at work for {project.Organization.Trim()}" : "Personal project",
                    project.Description,
                    $"Technologies: {string.Join(", ", project.Technologies)}",
                ]));
        }

        claims.AddRange(CoverLetter.ParagraphsOf(content.CoverLetter)
            .Select(paragraph => new ClaimToCheck(paragraph, ["Cover letter paragraph, check against the whole profile."])));
        return claims.Select(c => new ClaimToCheck(ResumeFormatting.Plain(c.Text),
            c.Facts.Select(ResumeFormatting.Plain).ToList())).ToList();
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
