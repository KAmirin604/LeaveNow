using System.Text.RegularExpressions;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Text;

namespace LeaveNow.Core.Tailoring;

/// <summary>
/// A job's missing skills are saved when it is scored, so a skill added to the profile since then must stop counting as
/// missing: otherwise tailoring is told never to claim it, and the resume message still reports it.
/// </summary>
public static partial class MissingSkills
{
    /// <summary>
    /// Each missing skill split into its parts ("Rider, Jira and Confluence" is three), without the parts the profile now
    /// names as a skill: a part is covered when a profile skill's name, or the text in its brackets, appears in it as whole
    /// words, or it appears in the skill's name. An entry whose parts are all covered is gone; one partly covered keeps
    /// only its uncovered parts.
    /// </summary>
    public static IReadOnlyList<string> StillMissing(IEnumerable<string> missing, ProfileData profile)
    {
        var names = profile.Skills.SelectMany(skill => NamesOf(skill.Name)).Where(name => WordText.Normalize(name).Length > 0).ToList();
        var result = new List<string>();
        foreach (var entry in missing.Where(entry => !string.IsNullOrWhiteSpace(entry)))
        {
            var parts = Separators().Split(entry).Select(part => part.Trim()).Where(part => part.Length > 0).ToList();
            var left = parts.Where(part => !names.Any(name => WordText.ContainsPhrase(part, name) || WordText.ContainsPhrase(name, part))).ToList();
            if (left.Count == parts.Count)
            {
                result.Add(entry.Trim());
            }
            else if (left.Count > 0)
            {
                result.Add(string.Join(", ", left));
            }
        }

        return result;
    }

    /// <summary>"SOAP web services (EU TRACES API)" names both "SOAP web services" and "EU TRACES API".</summary>
    private static IEnumerable<string> NamesOf(string skill)
    {
        var open = skill.IndexOf('(');
        if (open < 0)
        {
            yield return skill;
            yield break;
        }

        yield return skill[..open];
        yield return skill[(open + 1)..].TrimEnd(')', ' ');
    }

    [GeneratedRegex(@",|;|/|\band\b|\bor\b", RegexOptions.IgnoreCase)]
    private static partial Regex Separators();
}
