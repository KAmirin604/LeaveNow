using System.Net;
using System.Text.RegularExpressions;
using LeaveNow.Core.Profiles;

namespace LeaveNow.Infrastructure.Capture;

/// <summary>One piece of the user's personal data and how to find it. <see cref="Label"/> names it without repeating it.</summary>
public sealed record PersonalTerm(string Label, Regex Pattern);

public sealed record ScrubResult(string Html, IReadOnlyList<string> Leftovers);

/// <summary>
/// Removes personal data from a captured page before it can become a test fixture: executable scripts (they carry
/// the logged-in user's state), hidden form tokens, LinkedIn member IDs, profile links, LinkedIn-hosted images, signed links to
/// the user's resume files, text the sites themselves mark as private, typed cover letters, salaries shown back on a
/// review page, every email address, and the name, email, phone, employers and schools from the profile, also when a
/// file name joins them with underscores or dots. It then decodes HTML, URL and JSON escapes and searches again, and
/// reports anything that survived, so an encoded copy of the user's name can't slip through.
/// </summary>
public static partial class CaptureScrubber
{
    public const string Placeholder = "[removed]";

    private const RegexOptions Matching = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // Letters and digits only, so "Aisha_Rahman_Resume.pdf" and "aisha.rahman" still match a name part.
    private const string WordStart = @"(?<![\p{L}\p{N}])";
    private const string WordEnd = @"(?![\p{L}\p{N}])";

    private static readonly HashSet<string> NameConnectors = new(StringComparer.OrdinalIgnoreCase) { "bin", "binti", "binte", "bte" };

    /// <summary>The contact details plus the employers and schools, which forms show back as work history and education.</summary>
    public static IReadOnlyList<PersonalTerm> TermsFrom(ProfileData profile, IEnumerable<string> extraTerms)
    {
        var terms = TermsFrom(profile.Contact, extraTerms).ToList();
        foreach (var company in profile.Roles.Select(role => role.Company).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            AddPhrase(terms, "employer", company);
        }

        foreach (var school in profile.Education.Select(entry => entry.Institution).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            AddPhrase(terms, "school", school);
        }

        return terms;
    }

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
        text = MaskedElement().Replace(text, "${open}${close}");
        text = TextareaText().Replace(text, "${open}${close}");
        text = SalaryShownBack().Replace(text, $"${{label}}{Placeholder}${{close}}");
        text = WorkHistoryDates().Replace(text, Placeholder);
        text = SplitWorkHistoryDate().Replace(text, $"${{open}}{Placeholder}${{close}}");
        text = LinkedInMemberUrn().Replace(text, $"${{prefix}}{Placeholder}");
        text = LinkedInMemberId().Replace(text, Placeholder);
        text = LinkedInProfileLink().Replace(text, $"linkedin.com/in/{Placeholder}");
        text = LinkedInImage().Replace(text, Placeholder);
        text = ResumeLink().Replace(text, $"${{key}}{Placeholder}");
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
            terms.Add(new PersonalTerm(label, new Regex($@"{WordStart}{string.Join(@"[\s _.]+", words.Select(Regex.Escape))}{WordEnd}", Matching)));
        }
    }

    private static Regex WholeWord(string word) => new($"{WordStart}{Regex.Escape(word)}{WordEnd}", Matching);

    private static Regex Digits(string digits) =>
        new($@"(?<!\d){string.Join(@"[\s\-().]*", digits.Select(digit => digit.ToString()))}(?!\d)", Matching);

    // Malaysian numbers appear with the country code (+60 12-345 6789), without it (012-345 6789), and on LinkedIn's
    // review page as the bare subscriber number (123456789).
    private static IEnumerable<string> PhoneVariants(string digits)
    {
        yield return digits;
        var subscriber = digits.StartsWith("60", StringComparison.Ordinal) ? digits[2..]
            : digits.StartsWith('0') ? digits[1..]
            : null;
        if (subscriber is null)
        {
            yield break;
        }

        yield return "0" + subscriber;
        yield return "60" + subscriber;
        if (subscriber.Length >= 8)
        {
            yield return subscriber;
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

    /// <summary>
    /// An element a site marks as private for its session recorder (JobStreet's work history and phone number), emptied.
    /// The balancing group steps over elements of the same name nested inside it.
    /// </summary>
    [GeneratedRegex(
        @"(?<open><(?<tag>[a-z][a-z0-9]*)\b[^>]*\bdata-(?:hj-masked|hj-suppress|adora-mask)\b[^>]*>)(?:<\k<tag>\b[^>]*>(?<depth>)|</\k<tag>\s*>(?<-depth>)|(?!</?\k<tag>\b)[\s\S])*?(?(depth)(?!))(?<close></\k<tag>\s*>)",
        RegexOptions.IgnoreCase)]
    private static partial Regex MaskedElement();

    /// <summary>A textarea holds what the user wrote, such as a saved cover letter.</summary>
    [GeneratedRegex(@"(?<open><textarea\b[^>]*>)[\s\S]*?(?<close></textarea\s*>)", RegexOptions.IgnoreCase)]
    private static partial Regex TextareaText();

    /// <summary>A review page shows each answer as a paragraph after its question, such as "Current Salary" then "5000".</summary>
    [GeneratedRegex(@"(?<label><p\b[^>]*>[^<]*\bsalary\b[^<]*</p>\s*<p\b[^>]*>)[^<]*(?<close></p>)", RegexOptions.IgnoreCase)]
    private static partial Regex SalaryShownBack();

    /// <summary>Work history and education dates as JobStreet's profile shows them: "Mar 2024 - Present (2 years)", "Finished 2024".</summary>
    [GeneratedRegex(
        @"\b(?:(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*\s+\d{4}\s*[-–]\s*(?:Present|(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*\s+\d{4})(?:\s*\([^)<]*\))?|Finished\s+\d{4})",
        RegexOptions.IgnoreCase)]
    private static partial Regex WorkHistoryDates();

    /// <summary>LinkedIn prints a month and year as separate paragraphs: <c>&lt;p&gt;3&lt;/p&gt;&lt;p&gt;/&lt;/p&gt;&lt;p&gt;2024&lt;/p&gt;</c>.</summary>
    [GeneratedRegex(@"(?<open><p\b[^>]*>)\d{1,2}</p>\s*<p\b[^>]*>/</p>\s*<p\b[^>]*>\d{4}(?<close></p>)", RegexOptions.IgnoreCase)]
    private static partial Regex SplitWorkHistoryDate();

    [GeneratedRegex(@"(?<prefix>urn(?::|%3A)li(?::|%3A)(?:fsd_profile|fs_miniProfile|fs_profile|member|guideJobs)(?::|%3A))[A-Za-z0-9_-]+", RegexOptions.IgnoreCase)]
    private static partial Regex LinkedInMemberUrn();

    /// <summary>LinkedIn member IDs start with ACoA wherever they appear, also outside a URN.</summary>
    [GeneratedRegex(@"\bACoA[A-Za-z0-9_-]{6,}")]
    private static partial Regex LinkedInMemberId();

    [GeneratedRegex(@"linkedin\.com/in/[^/""'?#\s<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex LinkedInProfileLink();

    /// <summary>
    /// Every image LinkedIn hosts. Profile photos are the user's, and the logos on profile and review cards name the
    /// user's employers and schools as one joined word in the file name, which the phrase terms can't match.
    /// </summary>
    [GeneratedRegex(@"https?://media\.licdn\.com/dms/image/[^""'\s<>]*", RegexOptions.IgnoreCase)]
    private static partial Regex LinkedInImage();

    /// <summary>LinkedIn's signed /ambry/ links open the user's uploaded resume files.</summary>
    [GeneratedRegex(@"(?<key>x-li-ambry-ep=)[^""'&\s<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex ResumeLink();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailAddress();

    [GeneratedRegex(@"\\u([0-9a-fA-F]{4})")]
    private static partial Regex JsonUnicodeEscape();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex NameWord();

    [GeneratedRegex(@"linkedin\.com/in/([^/?#\s]+)", RegexOptions.IgnoreCase)]
    private static partial Regex LinkedInSlug();
}
