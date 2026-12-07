using System.Globalization;
using System.Text.RegularExpressions;

namespace LeaveNow.Core.Screening;

/// <summary>A monthly salary range in one currency.</summary>
public sealed record SalaryRange(string Currency, decimal MinMonthly, decimal MaxMonthly);

/// <summary>
/// Reads the salary text a listing shows. A heuristic: when the text is unclear (hourly or daily pay, no number) it
/// returns null, and screening never rejects on an unknown salary. Text without a period counts as monthly, the usual
/// case in Malaysia; if it was really yearly the figure only looks higher, so it can't cause a wrong rejection.
/// </summary>
public static partial class SalaryParser
{
    private static readonly string[] OtherCurrencies = ["usd", "sgd", "eur", "gbp", "aud", "idr", "php", "thb", "inr", "cny", "hkd", "jpy"];

    public static SalaryRange? ParseMonthly(string? text, string defaultCurrency)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var lower = text.ToLowerInvariant();
        if (UnsupportedPeriod().IsMatch(lower))
        {
            return null;
        }

        var amounts = Amount().Matches(lower).Select(ParseAmount).ToList();
        if (amounts.Count == 0)
        {
            return null;
        }

        amounts = SpreadThousandsSuffix(amounts);

        var min = amounts[0].Value;
        var max = amounts.Count > 1 ? amounts[1].Value : min;
        if (max < min)
        {
            (min, max) = (max, min);
        }

        if (Yearly().IsMatch(lower))
        {
            min /= 12;
            max /= 12;
        }

        return new SalaryRange(Currency(lower, defaultCurrency), Math.Round(min), Math.Round(max));
    }

    private static List<ParsedAmount> SpreadThousandsSuffix(List<ParsedAmount> amounts) =>
        amounts.Any(amount => amount.Thousands)
            ? amounts.Select(amount => amount.Thousands || amount.Value >= 1000 ? amount : amount with { Value = amount.Value * 1000 }).ToList()
            : amounts;

    private static ParsedAmount ParseAmount(Match match)
    {
        var value = decimal.Parse(match.Groups["number"].Value.Replace(",", ""), CultureInfo.InvariantCulture);
        var thousands = match.Groups["k"].Success;
        return new ParsedAmount(thousands ? value * 1000 : value, thousands);
    }

    private static string Currency(string lower, string defaultCurrency)
    {
        if (Ringgit().IsMatch(lower))
        {
            return "MYR";
        }

        foreach (var code in OtherCurrencies)
        {
            if (Regex.IsMatch(lower, $@"\b{code}\b"))
            {
                return code.ToUpperInvariant();
            }
        }

        return defaultCurrency;
    }

    private readonly record struct ParsedAmount(decimal Value, bool Thousands);

    [GeneratedRegex(@"(?<number>\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?)\s*(?<k>k\b)?")]
    private static partial Regex Amount();

    [GeneratedRegex(@"\b(?:rm|myr)")]
    private static partial Regex Ringgit();

    [GeneratedRegex(@"\b(?:year|yearly|annum|annual|annually|p\.a|yr)\b")]
    private static partial Regex Yearly();

    [GeneratedRegex(@"\b(?:hour|hourly|hr|day|daily|week|weekly)\b")]
    private static partial Regex UnsupportedPeriod();
}
