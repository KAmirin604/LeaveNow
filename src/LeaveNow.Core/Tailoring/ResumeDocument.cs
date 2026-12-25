using System.Globalization;
using LeaveNow.Core.Profiles;

namespace LeaveNow.Core.Tailoring;

/// <summary>The finished resume for one job: what the renderer lays out, section by section.</summary>
/// <param name="Skills">In the profile's group order, with the ungrouped skills last.</param>
/// <param name="Achievements">Every one in the profile, without any that only repeat a project shown on the resume.</param>
public sealed record ResumeDocument(
    ContactInfo Contact,
    string Summary,
    IReadOnlyList<SkillGroup> Skills,
    IReadOnlyList<ResumeRole> Roles,
    IReadOnlyList<ResumeProject> Projects,
    IReadOnlyList<EducationEntry> Education,
    IReadOnlyList<string> Certifications,
    IReadOnlyList<string> Achievements,
    IReadOnlyList<LanguageEntry> Languages)
{
    public IReadOnlyList<string> Activities { get; init; } = [];

    /// <summary>
    /// Ever shorter versions of this resume, for when it runs past two pages (decision 7). First each role, oldest
    /// first, keeps only its first bullet; then each role, oldest first, loses its last bullet. Recent work stays whole
    /// for as long as possible.
    /// </summary>
    public IEnumerable<ResumeDocument> Shortened()
    {
        var roles = Roles.ToList();
        var oldestFirst = Enumerable.Range(0, roles.Count).OrderBy(i => roles[i].SortKey).ThenByDescending(i => i).ToList();
        foreach (var keep in new[] { 1, 0 })
        {
            foreach (var index in oldestFirst)
            {
                if (roles[index].Bullets.Count > keep)
                {
                    var role = roles[index];
                    var retained = role.Bullets.Where((text, i) => i < keep || role.Emphasized.Contains(text)).ToList();
                    if (retained.Count == role.Bullets.Count) continue;
                    roles[index] = role with { Bullets = retained };
                    yield return this with { Roles = roles.ToList() };
                }
            }
        }
    }
}

public sealed record ResumeRole(string Title, string Company, string Location, string StartDate, string EndDate, IReadOnlyList<string> Bullets)
{
    // Only user formatting protects a point from page trimming, not emphasis added by the writer.
    public IReadOnlySet<string> Emphasized { get; init; } = new HashSet<string>();

    /// <summary>
    /// Orders roles by when they ended, then started: "Present" is newest, and a date that can't be read is treated as
    /// oldest.
    /// </summary>
    public (int End, int Start) SortKey => (ResumeDate(EndDate), ResumeDate(StartDate));

    private static int ResumeDate(string text)
    {
        var value = text.Trim();
        if (value.Equals("Present", StringComparison.OrdinalIgnoreCase))
        {
            return int.MaxValue;
        }

        if (DateTime.TryParseExact(value, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month))
        {
            return month.Year * 12 + month.Month;
        }

        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year is > 1900 and < 3000
            ? year * 12 + 12
            : int.MinValue;
    }
}

/// <param name="Name">The profile's group label, or empty for skills without one.</param>
public sealed record SkillGroup(string Name, IReadOnlyList<string> Skills);

/// <param name="Organization">The employer it was delivered for; empty for a personal project.</param>
public sealed record ResumeProject(string Name, string Organization, string Description, IReadOnlyList<string> Technologies, string Url)
{
    public string Subheading { get; init; } = "";
    public bool IsWork => Organization.Trim().Length > 0;

    /// <summary>
    /// The name without a trailing "(placement, year)", which is how resumes write hackathon results:
    /// "Impact Hack (Top 10 Finalist, 2023)" has the title "Impact Hack".
    /// </summary>
    public string Title => Split().Title;

    /// <summary>What the parentheses say besides the year, such as "Top 10 Finalist"; empty when there is nothing.</summary>
    public string Subtitle => Split().Subtitle;

    public string Year => Split().Year;

    /// <summary>A dated result such as "Impact Hack (Top 10 Finalist, 2023)", shown under Achievements rather than Projects.</summary>
    public bool IsHackathon => Year.Length > 0;

    private (string Title, string Subtitle, string Year) Split()
    {
        var name = Name.Trim();
        var open = name.LastIndexOf('(');
        if (!name.EndsWith(')') || open <= 0)
        {
            return (name, "", "");
        }

        var parts = name[(open + 1)..^1].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        var year = parts.Count > 0 && IsYear(parts[^1]) ? parts[^1] : "";
        if (year.Length > 0)
        {
            parts.RemoveAt(parts.Count - 1);
        }

        return (name[..open].Trim(), string.Join(", ", parts), year);
    }

    private static bool IsYear(string text) =>
        text.Length == 4 && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year is > 1900 and < 3000;
}
