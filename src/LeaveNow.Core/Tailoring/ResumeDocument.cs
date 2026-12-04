using System.Globalization;
using LeaveNow.Core.Profiles;

namespace LeaveNow.Core.Tailoring;

/// <summary>The finished resume for one job: what the renderer lays out, section by section.</summary>
public sealed record ResumeDocument(
    ContactInfo Contact,
    string Summary,
    IReadOnlyList<string> Skills,
    IReadOnlyList<ResumeRole> Roles,
    IReadOnlyList<ResumeProject> Projects,
    IReadOnlyList<EducationEntry> Education,
    IReadOnlyList<string> Certifications,
    IReadOnlyList<string> Achievements,
    IReadOnlyList<LanguageEntry> Languages)
{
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
                    roles[index] = roles[index] with { Bullets = roles[index].Bullets.Take(keep).ToList() };
                    yield return this with { Roles = roles.ToList() };
                }
            }
        }
    }
}

public sealed record ResumeRole(string Title, string Company, string Location, string StartDate, string EndDate, IReadOnlyList<string> Bullets)
{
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

public sealed record ResumeProject(string Name, string Description, IReadOnlyList<string> Technologies, string Url);
