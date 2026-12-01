using System.Globalization;
using System.Text.RegularExpressions;

namespace LeaveNow.Core.Screening;

/// <summary>
/// Finds the minimum years of experience a job description asks for. A heuristic: it only counts a number of years in
/// a sentence that mentions experience, takes the lower end of a range ("5-7 years" is 5), takes the highest such
/// minimum when several appear, and ignores anything above <see cref="MaxPlausibleYears"/> (usually company history,
/// not a requirement). Returns null when it finds nothing, and screening never rejects on null.
/// </summary>
public static partial class RequiredYearsParser
{
    public const int MaxPlausibleYears = 15;

    public static int? Parse(string description)
    {
        int? required = null;
        foreach (var sentence in SentenceBreak().Split(description))
        {
            if (!Experience().IsMatch(sentence))
            {
                continue;
            }

            foreach (Match match in Years().Matches(sentence))
            {
                var years = int.Parse(match.Groups["min"].Value, CultureInfo.InvariantCulture);
                if (years <= MaxPlausibleYears && years > (required ?? -1))
                {
                    required = years;
                }
            }
        }

        return required;
    }

    [GeneratedRegex(@"[\r\n;•]+|(?<=[a-z\)])\.\s+(?=[A-Z])")]
    private static partial Regex SentenceBreak();

    [GeneratedRegex(@"\b(?:experienced?|exp|pengalaman)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Experience();

    [GeneratedRegex(@"(?<!\d)(?<min>\d{1,2})\s*(?:\+|plus)?\s*(?:(?:-|–|to)\s*\d{1,2}\s*\+?\s*)?(?:years?|yrs?|tahun)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Years();
}
