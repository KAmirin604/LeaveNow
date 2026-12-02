using System.Globalization;
using System.Text.RegularExpressions;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>
/// Turns "Posted 3 weeks ago" (LinkedIn) or "6h ago" / "30+d ago" (JobStreet) into a time. On JobStreet "m" means
/// minutes. Months count as 30 days, years as 365.
/// </summary>
public static partial class PostedAge
{
    public static DateTimeOffset? Parse(string? text, DateTimeOffset now)
    {
        var match = Age().Match(text ?? "");
        if (!match.Success)
        {
            return null;
        }

        var count = int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture);
        TimeSpan? age = match.Groups["unit"].Value.ToLowerInvariant() switch
        {
            "m" or "min" or "mins" or "minute" or "minutes" => TimeSpan.FromMinutes(count),
            "h" or "hr" or "hrs" or "hour" or "hours" => TimeSpan.FromHours(count),
            "d" or "day" or "days" => TimeSpan.FromDays(count),
            "w" or "week" or "weeks" => TimeSpan.FromDays(7 * count),
            "mo" or "month" or "months" => TimeSpan.FromDays(30 * count),
            "y" or "year" or "years" => TimeSpan.FromDays(365 * count),
            _ => null,
        };
        return age is { } span ? now - span : null;
    }

    // LinkedIn renders the age twice with no space between ("3 weeks ago3 weeks ago"), so "ago" may run into a digit.
    [GeneratedRegex(@"\b(?<count>\d+)\+?\s*(?<unit>minutes?|mins?|m|hours?|hrs?|h|days?|d|weeks?|w|months?|mo|years?|y)\+?\s+ago(?![a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex Age();
}
