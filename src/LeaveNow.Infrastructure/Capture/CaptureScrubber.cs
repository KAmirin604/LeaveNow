using System.Net;
using System.Text.RegularExpressions;
using LeaveNow.Core.Profiles;

namespace LeaveNow.Infrastructure.Capture;

/// <summary>One piece of the user's personal data and how to find it. <see cref="Label"/> names it without repeating it.</summary>
public sealed record PersonalTerm(string Label, Regex Pattern);

public sealed record ScrubResult(string Html, IReadOnlyList<string> Leftovers);

/// <summary>
/// Removes personal data from a captured page before it can become a test fixture: executable scripts (they carry
/// the logged-in user's state), hidden form tokens, LinkedIn member IDs and profile links, every email address, and
/// the name, email and phone from the profile. It then decodes HTML, URL and JSON escapes and searches again, and
/// reports anything that survived, so an encoded copy of the user's name can't slip through.
/// </summary>
public static partial class CaptureScrubber
{
    public const string Placeholder = "[removed]";

    private const RegexOptions Matching = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly HashSet<string> NameConnectors = new(StringComparer.OrdinalIgnoreCase) { "bin", "binti", "binte", "bte" };

    public static IReadOnlyList<PersonalTerm> TermsFrom(ContactInfo contact, IEnumerable<string> extraTerms)
    {
        var terms = new List<PersonalTerm>();
        AddPhrase(terms, "full name", contact.FullName);

        var nameParts = NameWord().Matches(contact.FullName)
            .Select(match => match.Value)
            .Where(word => word.Length >= 3 && !NameConnectors.Contains(word))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        for (var i = 0; i < nameParts.Count; i++)
        {
            terms.Add(new PersonalTerm($"name part {i + 1}", WholeWord(nameParts[i])));
        }

        var email = contact.Email.Trim();
        if (email.Contains('@'))
        {
            terms.Add(new PersonalTerm("email", new Regex(Regex.Escape(email), Matching)));
            var localPart = email.Split('@')[0];
            if (localPart.Length >= 3)
            {
                terms.Add(new PersonalTerm("email name", WholeWord(localPart)));
            }
        }

        var digits = new string(contact.Phone.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length >= 7)
        {
            foreach (var variant in PhoneVariants(digits))
            {
                terms.Add(new PersonalTerm("phone", Digits(variant)));
            }
        }

        if (LinkedInSlug().Match(contact.LinkedInUrl) is { Success: true } slug)
        {
            terms.Add(new PersonalTerm("LinkedIn profile", new Regex(Regex.Escape(slug.Groups[1].Value), Matching)));
        }

        foreach (var extra in extraTerms)
        {
            AddPhrase(terms, "extra term", extra);
        }

        return terms;
    }

    public static ScrubResult Scrub(string html, IReadOnlyList<PersonalTerm> terms)
    {
        var text = ExecutableScript().Replace(html, "");
        text = HiddenInput().Replace(text, "");
        text = TokenMeta().Replace(text, "");
        text = LinkedInMemberUrn().Replace(text, $"urn:li:$1:{Placeholder}");
        text = LinkedInProfileLink().Replace(text, $"linkedin.com/in/{Placeholder}");
        text = EmailAddress().Replace(text, Placeholder);
        foreach (var term in terms)
        {
            text = term.Pattern.Replace(text, Placeholder);
        }

        var decoded = Decode(text);
        var leftovers = terms.Where(term => term.Pattern.IsMatch(decoded)).Select(term => term.Label).Distinct().ToList();
        return new ScrubResult(text, leftovers);
    }

    private static void AddPhrase(List<PersonalTerm> terms, string label, string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 0)
        {
            terms.Add(new PersonalTerm(label, new Regex($@"(?<!\w){string.Join(@"[\s\u00A0]+", words.Select(Regex.Escape))}(?!\w)", Matching)));
        }
    }

    private static Regex WholeWord(string word) => new($@"(?<!\w){Regex.Escape(word)}(?!\w)", Matching);

    private static Regex Digits(string digits) =>
        new($@"(?<!\d){string.Join(@"[\s\-().]*", digits.Select(digit => digit.ToString()))}(?!\d)", Matching);

    // Malaysian numbers appear both with the country code (+60 12-345 6789) and without it (012-345 6789).
    private static IEnumerable<string> PhoneVariants(string digits)
    {
        yield return digits;
        if (digits.StartsWith("60", StringComparison.Ordinal))
        {
            yield return "0" + digits[2..];
        }
        else if (digits.StartsWith('0'))
        {
            yield return "60" + digits[1..];
        }
    }

    private static string Decode(string text)
    {
        var unescaped = JsonUnicodeEscape().Replace(text, match => ((char)Convert.ToInt32(match.Groups[1].Value, 16)).ToString());
        return WebUtility.UrlDecode(WebUtility.HtmlDecode(unescaped));
    }

    [GeneratedRegex(@"<script\b(?![^>]*\btype\s*=\s*[""']?application/(?:ld\+)?json)[^>]*>.*?</script\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ExecutableScript();

    [GeneratedRegex(@"<input\b[^>]*\btype\s*=\s*[""']?hidden\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex HiddenInput();

    [GeneratedRegex(@"<meta\b[^>]*(?:csrf|token)[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex TokenMeta();

    [GeneratedRegex(@"urn:li:(fsd_profile|fs_miniProfile|fs_profile|member):[A-Za-z0-9_-]+")]
    private static partial Regex LinkedInMemberUrn();

    [GeneratedRegex(@"linkedin\.com/in/[^/""'?#\s<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex LinkedInProfileLink();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailAddress();

    [GeneratedRegex(@"\\u([0-9a-fA-F]{4})")]
    private static partial Regex JsonUnicodeEscape();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex NameWord();

    [GeneratedRegex(@"linkedin\.com/in/([^/?#\s]+)", RegexOptions.IgnoreCase)]
    private static partial Regex LinkedInSlug();
}
