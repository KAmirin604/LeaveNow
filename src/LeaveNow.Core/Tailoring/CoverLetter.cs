using System.Text.RegularExpressions;
using LeaveNow.Core.Profiles;

namespace LeaveNow.Core.Tailoring;

/// <summary>The finished cover letter for one job: the profile's contact details around the paragraphs Claude wrote.</summary>
public sealed partial record CoverLetter(ContactInfo Contact, IReadOnlyList<string> Paragraphs)
{
    public const string Greeting = "Dear Hiring Manager,";
    public const string SignOff = "Sincerely,";

    /// <summary>The letter for <paramref name="content"/>, or null when it has no cover letter.</summary>
    public static CoverLetter? From(TailoredContent content, ContactInfo contact)
    {
        var paragraphs = ParagraphsOf(ResumeFormatting.Plain(content.CoverLetter));
        return paragraphs.Count == 0 ? null : new CoverLetter(contact, paragraphs);
    }

    public static IReadOnlyList<string> ParagraphsOf(string body) =>
        BlankLine().Split(body.ReplaceLineEndings("\n"))
            .Select(paragraph => Whitespace().Replace(paragraph, " ").Trim())
            .Where(paragraph => paragraph.Length > 0)
            .ToList();

    /// <summary>The letter as plain text, greeting to name, for a form's cover letter box.</summary>
    public string ToText() =>
        string.Join("\n\n", [Greeting, .. Paragraphs, $"{SignOff}\n{Contact.FullName.Trim()}"]);

    [GeneratedRegex(@"\n[ \t]*\n")]
    private static partial Regex BlankLine();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
