using LeaveNow.Core.Text;

namespace LeaveNow.Core.Jobs;

/// <summary>
/// The "same job" key: normalized title plus company without legal suffixes. A repost under a new ID, or the same
/// job on both sites, gets the same key. It's an exact match on the normalized text, so it's predictable and indexable.
/// </summary>
public static class JobDedupe
{
    private static readonly HashSet<string> LegalSuffixes = ["sdn", "bhd", "berhad", "pte", "ltd", "limited", "inc", "llc", "plc", "corp", "co", "m"];

    public static string Key(string title, string company) => $"{WordText.Normalize(title)}|{CompanyKey(company)}";

    /// <summary>"ACME (M) Sdn. Bhd." becomes "acme". Never strips the last word, so a company called "Inc" stays "inc".</summary>
    public static string CompanyKey(string company)
    {
        var words = WordText.Normalize(company).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && LegalSuffixes.Contains(words[^1]))
        {
            words.RemoveAt(words.Count - 1);
        }

        return string.Join(' ', words);
    }
}
