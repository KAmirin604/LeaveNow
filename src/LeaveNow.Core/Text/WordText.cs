using System.Text;

namespace LeaveNow.Core.Text;

/// <summary>Case- and punctuation-insensitive word matching for company names and keywords.</summary>
public static class WordText
{
    /// <summary>Lower-case words separated by single spaces. '#' and '+' count as letters so "C#" and "C++" survive.</summary>
    public static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
        {
            builder.Append(IsWordChar(c) ? c : ' ');
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '#' or '+';

    /// <summary>True when <paramref name="phrase"/> appears in <paramref name="text"/> as whole words: "intern" matches "Senior Intern" but not "International".</summary>
    public static bool ContainsPhrase(string text, string phrase)
    {
        var needle = Normalize(phrase);
        return needle.Length > 0 && $" {Normalize(text)} ".Contains($" {needle} ", StringComparison.Ordinal);
    }
}
