using System.Text.RegularExpressions;

namespace LeaveNow.Core.Profiles;

// The profile stores only three inline styles. Never interpret profile or model text as HTML.
public static partial class ResumeFormatting
{
    public readonly record struct Run(string Text, bool Bold, bool Italic, bool Underline)
    {
        public bool Styled => Bold || Italic || Underline;
    }

    [GeneratedRegex(@"\[/?[biu]\]")]
    private static partial Regex Marker();

    public static string Plain(string value) => Marker().Replace(value, "");
    public static bool HasStyle(string value) => Marker().IsMatch(value);

    public static IEnumerable<Run> Runs(string value)
    {
        var start = 0;
        var active = new HashSet<char>();
        foreach (Match match in Marker().Matches(value))
        {
            if (match.Index > start)
                yield return new(value[start..match.Index], active.Contains('b'), active.Contains('i'), active.Contains('u'));
            if (match.Value[1] == '/') active.Remove(match.Value[2]);
            else active.Add(match.Value[1]);
            start = match.Index + match.Length;
        }
        if (start < value.Length)
            yield return new(value[start..], active.Contains('b'), active.Contains('i'), active.Contains('u'));
    }

    public static string Preserve(string source, string rewrite)
    {
        var candidate = rewrite.Trim();
        if (!HasStyle(source)) return candidate;
        var runs = Runs(candidate).ToList();
        var index = 0;
        var offset = 0;
        foreach (var original in Runs(source).Where(r => r.Styled))
        {
            while (true)
            {
                if (index == runs.Count) return source.Trim();
                var run = runs[index];
                var position = run.Text.IndexOf(original.Text, offset, StringComparison.Ordinal);
                if (position >= 0 && (!original.Bold || run.Bold) && (!original.Italic || run.Italic)
                    && (!original.Underline || run.Underline))
                {
                    offset = position + original.Text.Length;
                    break;
                }
                index++;
                offset = 0;
            }
        }
        return candidate;
    }
}
