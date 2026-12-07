using System.Globalization;
using System.Text.RegularExpressions;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Settings;

namespace LeaveNow.Core.Applying;

/// <summary>Everything a form may be filled from (milestone 6 decision 1).</summary>
/// <param name="JobLocation">The job's location as the site lists it; it decides which currency a salary is given in.</param>
public sealed record ApplicantFacts(
    ProfileData Profile,
    JobPreferences Preferences,
    IReadOnlyList<AnswerBankEntry> AnswerBank,
    string ResumePdfPath,
    string? JobLocation = null)
{
    public bool JobInSingapore => JobLocation?.Contains("Singapore", StringComparison.OrdinalIgnoreCase) == true;
}

/// <param name="AnswerBankEntryId">The answer bank entry it came from, so its last use can be recorded.</param>
public sealed record FieldAnswer(string Value, int? AnswerBankEntryId = null);

public sealed record FilledField(FormField Field, FieldAnswer Answer);

/// <summary>What filling one form step comes to: every field it can fill, or the required fields nobody knows.</summary>
public abstract record StepFill
{
    private StepFill()
    {
    }

    /// <summary>Optional fields without an answer are left out and stay as they are.</summary>
    public sealed record Ready(IReadOnlyList<FilledField> Fields) : StepFill;

    /// <summary>The form must not be submitted: these required fields have no answer (decision 2).</summary>
    public sealed record Unknown(IReadOnlyList<FormField> Fields) : StepFill;
}

/// <summary>
/// Answers form fields (milestone 6 decision 1): the resume upload from the tailored PDF, a prefilled value as it is,
/// contact fields from the Profile, salary, notice period and work mode from the Preferences, and anything else from
/// the answer bank by normalised question. A choice field only takes an answer that is one of its options, so a
/// stored answer that doesn't fit makes the field unknown instead of picking something wrong.
/// </summary>
public sealed class AnswerResolver(ApplicantFacts facts)
{
    private static readonly IReadOnlyDictionary<string, Func<ContactInfo, string>> ContactByLabel = new Dictionary<string, Func<ContactInfo, string>>
    {
        ["name"] = c => c.FullName,
        ["full name"] = c => c.FullName,
        ["your name"] = c => c.FullName,
        ["email"] = c => c.Email,
        ["email address"] = c => c.Email,
        ["e mail"] = c => c.Email,
        ["e mail address"] = c => c.Email,
        ["phone"] = c => c.Phone,
        ["phone number"] = c => c.Phone,
        ["mobile"] = c => c.Phone,
        ["mobile number"] = c => c.Phone,
        ["mobile phone number"] = c => c.Phone,
        ["contact number"] = c => c.Phone,
        ["location"] = c => c.Location,
        ["city"] = c => c.Location,
        ["current location"] = c => c.Location,
        ["linkedin"] = c => c.LinkedInUrl,
        ["linkedin profile"] = c => c.LinkedInUrl,
        ["linkedin url"] = c => c.LinkedInUrl,
        ["linkedin profile url"] = c => c.LinkedInUrl,
    };

    private static readonly HashSet<string> EmailLabels = ["email", "email address", "e mail", "e mail address"];

    private static readonly string[] WorkModePhrases = ["work mode", "work arrangement", "workplace type", "work location type"];

    private readonly HashSet<int> _usedBankEntries = [];

    /// <summary>Answer bank entries used so far.</summary>
    public IReadOnlyCollection<int> UsedBankEntries => _usedBankEntries;

    public FieldAnswer? Resolve(FormField field)
    {
        if (field.Kind == FieldKind.File)
        {
            return new FieldAnswer(facts.ResumePdfPath);
        }

        // The profile's email wins over the one the site pre-filled, such as LinkedIn's account email. Other pre-filled
        // contact details stay: LinkedIn's phone number, say, pairs with its own country code field.
        var question = QuestionNormalizer.Normalize(field.Label);
        if (EmailLabels.Contains(question) && Fit(field, facts.Profile.Contact.Email) is { } email)
        {
            return new FieldAnswer(email);
        }

        // A Singapore employer reads the figure as SGD, so neither the MYR one nor one the site kept from a Malaysian
        // application goes in: the SGD setting does, else a saved answer, else the question is asked.
        var sgdSalary = facts.JobInSingapore && IsExpectedSalary(question);
        if (sgdSalary && facts.Preferences.ExpectedMonthlySalarySgd?.ToString(CultureInfo.InvariantCulture) is { } sgd && Fit(field, sgd) is { } fittedSgd)
        {
            return new FieldAnswer(fittedSgd);
        }

        if (!sgdSalary && !string.IsNullOrWhiteSpace(field.Value))
        {
            return new FieldAnswer(field.Value);
        }

        if (FromProfileOrPreferences(field, question) is { } known && Fit(field, known) is { } fitted)
        {
            return new FieldAnswer(fitted);
        }

        var entry = facts.AnswerBank.FirstOrDefault(a => a.NormalizedQuestion == question);
        if (entry is not null && Fit(field, entry.Answer) is { } stored)
        {
            _usedBankEntries.Add(entry.Id);
            return new FieldAnswer(stored, entry.Id);
        }

        return null;
    }

    public StepFill Fill(FormStep step)
    {
        var filled = new List<FilledField>();
        var unknown = new List<FormField>();
        foreach (var field in step.Fields)
        {
            if (Resolve(field) is { } answer)
            {
                filled.Add(new FilledField(field, answer));
            }
            else if (field.Required)
            {
                unknown.Add(field);
            }
        }

        return unknown.Count > 0 ? new StepFill.Unknown(unknown) : new StepFill.Ready(filled);
    }

    /// <summary>
    /// The answer as the field takes it: for a choice field the matching option's own text, for a number field the
    /// number. Null when the answer doesn't fit.
    /// </summary>
    public static string? Fit(FormField field, string answer)
    {
        var text = answer.Trim();
        if (text.Length == 0)
        {
            return null;
        }

        if (field.Kind == FieldKind.MultiSelect)
        {
            return FitList(field, text);
        }

        if (field.IsChoice)
        {
            return FitOption(field.Choices, text) ?? FitRange(field.Choices, text);
        }

        if (field.Kind == FieldKind.Number)
        {
            var digits = text.Replace(",", "").Replace(" ", "");
            return decimal.TryParse(digits, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
                ? number.ToString(CultureInfo.InvariantCulture)
                : null;
        }

        return text;
    }

    /// <summary>
    /// The option spelled exactly as the answer wins (milestone 6b decision 6), so a stored "&gt;2 Months" doesn't
    /// become "2 Months". Otherwise the one option with the same normalised text; two such options are ambiguous.
    /// </summary>
    private static string? FitOption(IReadOnlyList<string> options, string text)
    {
        var exact = options.FirstOrDefault(option => string.Equals(option.Trim(), text, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        var wanted = QuestionNormalizer.Normalize(text);
        var same = options.Where(option => QuestionNormalizer.Normalize(option) == wanted).Take(2).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>
    /// A number picks the one option whose range holds it, so 8000 is "RM 8K" and 4 is "3-5 years". When ranges
    /// overlap, an option for exactly that number wins: 0 is "No experience" rather than "Less than 1 year".
    /// </summary>
    private static string? FitRange(IReadOnlyList<string> options, string text)
    {
        if (OptionRange.ParseAnswer(text) is not { } number)
        {
            return null;
        }

        var holding = options
            .Select(option => (Option: option, Range: OptionRange.Parse(option)))
            .Where(candidate => candidate.Range?.Contains(number) == true)
            .ToList();
        if (holding.Count > 1)
        {
            holding = holding.Where(candidate => candidate.Range!.Low == candidate.Range.High).ToList();
        }

        return holding.Count == 1 ? holding[0].Option : null;
    }

    /// <summary>
    /// Every listed option, in the field's order. The answer may separate them with semicolons or new lines, as stored,
    /// or with commas when typed; one part that isn't an option makes the whole answer not fit.
    /// </summary>
    private static string? FitList(FormField field, string text)
    {
        foreach (var separators in (char[][])[[';', '\n'], [',']])
        {
            var parts = text.Split(separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var picked = parts.Select(part => FitOption(field.Options, part)).ToList();
            if (parts.Length > 0 && picked.All(option => option is not null))
            {
                return string.Join(FormField.ListSeparator, field.Options.Where(picked.Contains));
            }
        }

        return null;
    }

    private string? FromProfileOrPreferences(FormField field, string question)
    {
        if (ContactByLabel.TryGetValue(question, out var read))
        {
            return read(facts.Profile.Contact);
        }

        if (IsExpectedSalary(question))
        {
            return facts.JobInSingapore ? null : facts.Preferences.ExpectedMonthlySalary?.ToString(CultureInfo.InvariantCulture);
        }

        if (question.Contains("notice period"))
        {
            return NoticePeriodIn(question, facts.Preferences.NoticePeriod);
        }

        if (field.IsChoice && WorkModePhrases.Any(question.Contains))
        {
            return field.Choices.FirstOrDefault(AllowedWorkMode);
        }

        return null;
    }

    private static readonly (string Unit, int Days)[] NoticeUnits = [("day", 1), ("week", 7), ("month", 30)];

    /// <summary>
    /// "How long is your notice period (month)?" wants a bare number, so "3 Months" becomes "3" there, or "12" when the
    /// question asks in weeks. A question that names no unit, or a stored period with no number, gets the text as saved.
    /// </summary>
    private static string NoticePeriodIn(string question, string saved)
    {
        var asked = NoticeUnits.Where(unit => Regex.IsMatch(question, $@"\b{unit.Unit}s?\b")).ToList();
        var match = Regex.Match(saved.ToLowerInvariant(), @"(\d+)\s*(day|week|month)");
        if (asked.Count != 1 || !match.Success)
        {
            return saved;
        }

        var days = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * NoticeUnits.Single(u => u.Unit == match.Groups[2].Value).Days;
        return (days / asked[0].Days).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// "Expected salary", "What's your expected monthly basic salary?", "Salary expectation". A current salary is not
    /// the expected one, so it comes from the answer bank or is asked.
    /// </summary>
    private static bool IsExpectedSalary(string question) =>
        question.Contains("salary") && (question.Contains("expected") || question.Contains("expectation"));

    private bool AllowedWorkMode(string option)
    {
        var text = QuestionNormalizer.Normalize(option).Replace(" ", "");
        return (facts.Preferences.AllowRemote && text.Contains("remote"))
            || (facts.Preferences.AllowHybrid && text.Contains("hybrid"))
            || (facts.Preferences.AllowOnSite && (text.Contains("onsite") || text.Contains("office")));
    }
}
