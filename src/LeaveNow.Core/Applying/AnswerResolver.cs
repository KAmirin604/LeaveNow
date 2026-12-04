using System.Globalization;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Settings;

namespace LeaveNow.Core.Applying;

/// <summary>Everything a form may be filled from (milestone 6 decision 1).</summary>
public sealed record ApplicantFacts(
    ProfileData Profile,
    JobPreferences Preferences,
    IReadOnlyList<AnswerBankEntry> AnswerBank,
    string ResumePdfPath);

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

    private static readonly string[] SalaryPhrases = ["expected salary", "expected monthly salary", "salary expectation"];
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

        if (!string.IsNullOrWhiteSpace(field.Value))
        {
            return new FieldAnswer(field.Value);
        }

        var question = QuestionNormalizer.Normalize(field.Label);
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

        if (field.IsChoice)
        {
            var wanted = QuestionNormalizer.Normalize(text);
            return field.Choices.FirstOrDefault(option => QuestionNormalizer.Normalize(option) == wanted);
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

    private string? FromProfileOrPreferences(FormField field, string question)
    {
        if (ContactByLabel.TryGetValue(question, out var read))
        {
            return read(facts.Profile.Contact);
        }

        if (SalaryPhrases.Any(question.Contains))
        {
            return facts.Preferences.ExpectedMonthlySalary?.ToString(CultureInfo.InvariantCulture);
        }

        if (question.Contains("notice period"))
        {
            return facts.Preferences.NoticePeriod;
        }

        if (field.IsChoice && WorkModePhrases.Any(question.Contains))
        {
            return field.Choices.FirstOrDefault(AllowedWorkMode);
        }

        return null;
    }

    private bool AllowedWorkMode(string option)
    {
        var text = QuestionNormalizer.Normalize(option).Replace(" ", "");
        return (facts.Preferences.AllowRemote && text.Contains("remote"))
            || (facts.Preferences.AllowHybrid && text.Contains("hybrid"))
            || (facts.Preferences.AllowOnSite && (text.Contains("onsite") || text.Contains("office")));
    }
}
