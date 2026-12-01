using System.Text;
using System.Text.RegularExpressions;

namespace LeaveNow.Core.Settings;

/// <summary>Turns a form question into a canonical key so the same question matches across sites and formatting.</summary>
public static partial class QuestionNormalizer
{
    public static string Normalize(string question)
    {
        var text = OptionalOrRequiredMarker().Replace(question.ToLowerInvariant(), " ");

        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            // '#' and '+' are kept so "C#" and "C++" stay distinct from "C".
            builder.Append(char.IsLetterOrDigit(c) || c is '#' or '+' ? c : ' ');
        }

        return Whitespace().Replace(builder.ToString(), " ").Trim();
    }

    [GeneratedRegex(@"\((optional|required)\)")]
    private static partial Regex OptionalOrRequiredMarker();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
