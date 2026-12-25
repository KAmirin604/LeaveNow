using LeaveNow.Core.Text;

namespace LeaveNow.Core.Profiles;

/// <param name="Added">One line per thing the parsed resume added, for the Profile page to show.</param>
public sealed record ProfileMergeResult(ProfileData Profile, IReadOnlyList<string> Added);

/// <summary>
/// Adds a newly parsed resume to the profile the user already has (milestone 5 decision 2). It never deletes or
/// overwrites: an empty field takes the parsed value, a list gains the items it lacks, and a matched role gains only the
/// bullets it lacks. Items match by name, ignoring case, spacing and punctuation.
/// </summary>
public static class ProfileMerge
{
    public static ProfileMergeResult Merge(ProfileData current, ProfileData parsed)
    {
        var added = new List<string>();

        var contact = current.Contact with
        {
            FullName = Fill(current.Contact.FullName, parsed.Contact.FullName, "Full name", added),
            Email = Fill(current.Contact.Email, parsed.Contact.Email, "Email", added),
            Phone = Fill(current.Contact.Phone, parsed.Contact.Phone, "Phone", added),
            Location = Fill(current.Contact.Location, parsed.Contact.Location, "Location", added),
            LinkedInUrl = Fill(current.Contact.LinkedInUrl, parsed.Contact.LinkedInUrl, "LinkedIn URL", added),
            GitHubUrl = Fill(current.Contact.GitHubUrl, parsed.Contact.GitHubUrl, "GitHub URL", added),
        };

        var merged = current with
        {
            Contact = contact,
            Summary = Fill(current.Summary, parsed.Summary, "Summary", added),
            OtherFacts = Fill(current.OtherFacts, parsed.OtherFacts, "Other facts", added),
            Skills = Union(current.Skills, parsed.Skills, s => s.Name, (mine, theirs) => mine with
            {
                Years = mine.Years ?? theirs.Years,
                Level = mine.Level ?? theirs.Level,
                Group = Fill(mine.Group, theirs.Group),
            }, s => $"Skill: {s.Name}", added),
            Roles = MergeRoles(current.Roles, parsed.Roles, added),
            Education = Union(current.Education, parsed.Education, e => $"{e.Institution} {e.Qualification}", (mine, theirs) => mine with
            {
                StartDate = Fill(mine.StartDate, theirs.StartDate),
                EndDate = Fill(mine.EndDate, theirs.EndDate),
                Cgpa = Fill(mine.Cgpa, theirs.Cgpa, $"CGPA at {mine.Institution}", added),
                Details = Fill(mine.Details, theirs.Details),
            }, e => $"Education: {e.Qualification}, {e.Institution}", added),
            Projects = Union(current.Projects, parsed.Projects, p => p.Name, (mine, theirs) => mine with
            {
                Organization = Fill(mine.Organization, theirs.Organization),
                Description = Fill(mine.Description, theirs.Description),
                Url = Fill(mine.Url, theirs.Url),
                Technologies = Union(mine.Technologies, theirs.Technologies, t => t, (m, _) => m, _ => "", []),
            }, p => $"Project: {p.Name}", added),
            Certifications = Union(current.Certifications, parsed.Certifications, c => c.Split('\n')[0],
                (mine, theirs) => MergeDetails(mine, theirs, "Certification", added), c => $"Certification: {c}", added),
            Achievements = Union(current.Achievements, parsed.Achievements, a => a, (m, _) => m, a => $"Achievement: {a}", added),
            Activities = Union(current.Activities, parsed.Activities, a => a.Split('\n')[0],
                (mine, theirs) => MergeDetails(mine, theirs, "Activity", added), a => $"Activity: {a}", added),
            Languages = Union(current.Languages, parsed.Languages, l => l.Language, (mine, theirs) => mine with
            {
                Level = Fill(mine.Level, theirs.Level),
            }, l => $"Language: {l.Language}", added),
        };

        return new ProfileMergeResult(merged, added);
    }

    private static string MergeDetails(string mine, string theirs, string label, List<string> added)
    {
        var known = mine.Split('\n').Select(Key).ToHashSet();
        foreach (var detail in theirs.Split('\n').Skip(1).Select(line => line.Trim()))
        {
            if (detail.Length == 0 || !known.Add(Key(detail))) continue;
            mine += "\n" + detail;
            added.Add($"{label} detail: {detail}");
        }
        return mine;
    }

    private static string Fill(string mine, string theirs) => string.IsNullOrWhiteSpace(mine) ? theirs : mine;

    private static string Fill(string mine, string theirs, string label, List<string> added)
    {
        if (string.IsNullOrWhiteSpace(mine) && !string.IsNullOrWhiteSpace(theirs))
        {
            added.Add($"{label}: {theirs}");
            return theirs;
        }

        return mine;
    }

    private static List<WorkRole> MergeRoles(List<WorkRole> current, List<WorkRole> parsed, List<string> added) =>
        Union(current, parsed, r => $"{r.Company} {r.Title}", (mine, theirs) =>
        {
            var newBullets = theirs.Bullets
                .Where(b => !string.IsNullOrWhiteSpace(b) && !mine.Bullets.Any(m => Key(m) == Key(b)))
                .DistinctBy(Key)
                .ToList();
            added.AddRange(newBullets.Select(b => $"Bullet in {mine.Title} at {mine.Company}: {b}"));
            return mine with
            {
                Location = Fill(mine.Location, theirs.Location),
                StartDate = Fill(mine.StartDate, theirs.StartDate),
                EndDate = Fill(mine.EndDate, theirs.EndDate),
                Bullets = [.. mine.Bullets, .. newBullets],
            };
        }, r => $"Role: {r.Title} at {r.Company}", added);

    private static List<T> Union<T>(
        List<T> current, List<T> parsed, Func<T, string> name, Func<T, T, T> mergeInto, Func<T, string> describe, List<string> added)
    {
        var result = new List<T>(current);
        foreach (var item in parsed)
        {
            var key = Key(name(item));
            if (key.Length == 0)
            {
                continue;
            }

            var match = result.FindIndex(existing => Key(name(existing)) == key);
            if (match >= 0)
            {
                result[match] = mergeInto(result[match], item);
            }
            else
            {
                result.Add(item);
                added.Add(describe(item));
            }
        }

        return result;
    }

    private static string Key(string text) => WordText.Normalize(ResumeFormatting.Plain(text));
}
