using LeaveNow.Core.Applying;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Settings;

namespace LeaveNow.Core.Tests.Applying;

public class AnswerResolverTests
{
    private const string Pdf = @"C:\data\resumes\7.pdf";

    private static AnswerResolver Resolver(params AnswerBankEntry[] bank)
    {
        var profile = new ProfileData
        {
            Contact = new ContactInfo { FullName = "Aisha Rahman", Email = "aisha@example.com", Phone = "+60 12-345 6789" },
        };
        var preferences = new JobPreferences { ExpectedMonthlySalary = 9000, NoticePeriod = "1 month", AllowOnSite = false, AllowHybrid = true };
        return new AnswerResolver(new ApplicantFacts(profile, preferences, bank, Pdf));
    }

    private static AnswerBankEntry Entry(int id, string question, string answer)
    {
        var entry = new AnswerBankEntry { Id = id, Answer = answer };
        entry.SetQuestion(question);
        return entry;
    }

    private static FormField Field(string label, FieldKind kind = FieldKind.Text, string[]? options = null, string? value = null) =>
        new() { Id = label, Label = label, Kind = kind, Required = true, Options = options ?? [], Value = value };

    [Fact]
    public void Contact_fields_come_from_the_profile_and_salary_and_notice_from_the_preferences()
    {
        var resolver = Resolver();

        Assert.Equal("Aisha Rahman", resolver.Resolve(Field("Full name*"))?.Value);
        Assert.Equal("aisha@example.com", resolver.Resolve(Field("Email address"))?.Value);
        Assert.Equal("+60 12-345 6789", resolver.Resolve(Field("Mobile phone number (required)"))?.Value);
        Assert.Equal("9000", resolver.Resolve(Field("What is your expected salary (MYR)?", FieldKind.Number))?.Value);
        Assert.Equal("1 month", resolver.Resolve(Field("Notice period"))?.Value);
        Assert.Equal("Hybrid", resolver.Resolve(Field("Preferred work arrangement", FieldKind.Radio, ["On-site", "Hybrid", "Remote"]))?.Value);
    }

    [Fact]
    public void The_resume_upload_is_the_tailored_pdf()
    {
        Assert.Equal(Pdf, Resolver().Resolve(Field("Resume", FieldKind.File, value: "old-resume.pdf"))?.Value);
    }

    [Fact]
    public void Anything_else_comes_from_the_answer_bank_by_normalised_question()
    {
        var resolver = Resolver(Entry(4, "years of experience with c#", "6"));

        var answer = resolver.Resolve(Field("Years of experience with C#?", FieldKind.Number));

        Assert.Equal(new FieldAnswer("6", 4), answer);
        Assert.Equal([4], resolver.UsedBankEntries);
    }

    [Fact]
    public void A_choice_takes_a_stored_answer_only_when_it_is_one_of_the_options()
    {
        var resolver = Resolver(Entry(1, "Are you authorised to work in Malaysia?", "yes"), Entry(2, "Highest education", "Diploma"));

        Assert.Equal("Yes", resolver.Resolve(Field("Are you authorised to work in Malaysia?", FieldKind.Radio, ["Yes", "No"]))?.Value);
        Assert.Null(resolver.Resolve(Field("Highest education", FieldKind.Select, ["Degree", "Master's"])));
        Assert.Equal([1], resolver.UsedBankEntries);
    }

    [Fact]
    public void A_prefilled_value_is_kept_and_an_empty_one_is_filled()
    {
        var resolver = Resolver();

        Assert.Equal("me@work.example", resolver.Resolve(Field("Email", value: "me@work.example"))?.Value);
        Assert.Equal("aisha@example.com", resolver.Resolve(Field("Email", value: "  "))?.Value);
    }

    [Fact]
    public void An_unknown_question_and_a_number_answered_in_words_stay_unknown()
    {
        var resolver = Resolver(Entry(1, "Years of experience with Go", "a few"));

        Assert.Null(resolver.Resolve(Field("How did you hear about us?")));
        Assert.Null(resolver.Resolve(Field("Years of experience with Go", FieldKind.Number)));
    }

    [Fact]
    public void A_step_with_an_unknown_required_field_is_not_ready_but_an_unknown_optional_one_is_skipped()
    {
        var resolver = Resolver();
        var optional = Field("Cover letter", FieldKind.LongText) with { Required = false };
        var unknown = Field("How did you hear about us?", FieldKind.Select, ["LinkedIn", "A friend"]);

        var ready = Assert.IsType<StepFill.Ready>(resolver.Fill(new FormStep { Fields = [Field("Full name"), optional] }));
        var blocked = Assert.IsType<StepFill.Unknown>(resolver.Fill(new FormStep { Fields = [Field("Full name"), unknown] }));

        Assert.Equal(["Full name"], ready.Fields.Select(f => f.Field.Label));
        Assert.Equal([unknown], blocked.Fields);
    }

    [Fact]
    public void A_checkbox_is_a_yes_or_no_question()
    {
        var resolver = Resolver(Entry(1, "I agree to the privacy policy", "Yes"));

        Assert.Equal("Yes", resolver.Resolve(Field("I agree to the privacy policy", FieldKind.Checkbox))?.Value);
    }
}
