using System.Globalization;
using System.Text.RegularExpressions;

namespace LeaveNow.Core.Applying;

/// <summary>
/// The numbers a choice option stands for (milestone 6b decision 6): "RM 8K" is 8000, "3-5 years" is 3 to 5, "Less
/// than 1 year" is below 1, "More than 5 years" and "&gt;2 Months" are above, "RM 50K or more" is 50000 and up, and "No
/// experience" is 0. An option with no number in it has no range.
/// </summary>
public sealed partial record OptionRange(decimal Low, bool LowOpen, decimal High, bool HighOpen)
{
    public bool IsExact => Low == High;

    public bool Contains(decimal number) =>
        (LowOpen ? number > Low : number >= Low) && (HighOpen ? number < High : number <= High);

    public static OptionRange? Parse(string option)
    {
        var text = option.Trim().ToLowerInvariant();
        if (NoneWords().IsMatch(text))
        {
            return new OptionRange(0, false, 0, false);
        }

        var numbers = Number().Matches(text).Select(ToNumber).ToList();
        if (numbers.Count == 0 || numbers.Count > 2)
        {
            return null;
        }

        if (numbers.Count == 2)
        {
            return numbers[0] <= numbers[1] ? new OptionRange(numbers[0], false, numbers[1], false) : null;
        }

        var only = numbers[0];
        if (Below().IsMatch(text))
        {
            return new OptionRange(0, false, only, true);
        }

        if (AboveOrEqual().IsMatch(text))
        {
            return new OptionRange(only, false, decimal.MaxValue, false);
        }

        return Above().IsMatch(text)
            ? new OptionRange(only, true, decimal.MaxValue, false)
            : new OptionRange(only, false, only, false);
    }

    /// <summary>A plain number such as "8000", "4", "8,500" or "8K", or null for any other answer.</summary>
    public static decimal? ParseAnswer(string answer)
    {
        var match = PlainNumber().Match(answer.Trim());
        return match.Success ? ToNumber(match) : null;
    }

    private static decimal ToNumber(Match match)
    {
        var number = decimal.Parse(match.Groups["number"].Value.Replace(",", ""), CultureInfo.InvariantCulture);
        return match.Groups["thousand"].Success ? number * 1000 : number;
    }

    [GeneratedRegex(@"(?<number>\d[\d,]*(?:\.\d+)?)\s*(?<thousand>k\b)?", RegexOptions.IgnoreCase)]
    private static partial Regex Number();

    [GeneratedRegex(@"^(?<number>\d[\d,]*(?:\.\d+)?)\s*(?<thousand>k)?$", RegexOptions.IgnoreCase)]
    private static partial Regex PlainNumber();

    [GeneratedRegex(@"^(?:no (?:experience|notice)|none|nil|immediate(?:ly)?)$")]
    private static partial Regex NoneWords();

    [GeneratedRegex(@"\b(?:less than|under|below|fewer than)\b|^<")]
    private static partial Regex Below();

    [GeneratedRegex(@"\b(?:or more|or above|and above)\b|\d\s*k?\s*\+")]
    private static partial Regex AboveOrEqual();

    [GeneratedRegex(@"\b(?:more than|over|above)\b|^>")]
    private static partial Regex Above();
}
