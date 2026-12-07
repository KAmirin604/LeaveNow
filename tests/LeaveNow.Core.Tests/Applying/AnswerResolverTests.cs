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
    public void A_job_in_singapore_gets_the_sgd_expected_salary_even_over_a_prefilled_figure()
    {
        var preferences = new JobPreferences { ExpectedMonthlySalary = 8000, ExpectedMonthlySalarySgd = 6500 };
        var resolver = new AnswerResolver(new ApplicantFacts(new ProfileData(), preferences, [], Pdf, "Singapore (Hybrid)"));

        Assert.Equal("6500", resolver.Resolve(Field("What is your expected salary per month?"))?.Value);
        Assert.Equal("6500", resolver.Resolve(Field("Expected salary", value: "8000"))?.Value);
    }

    [Fact]
    public void A_job_in_singapore_without_an_sgd_salary_uses_a_saved_answer_or_asks_and_never_the_myr_figure()
    {
        var preferences = new JobPreferences { ExpectedMonthlySalary = 8000 };
        var asked = new AnswerResolver(new ApplicantFacts(new ProfileData(), preferences, [], Pdf, "Singapore"));
        var saved = new AnswerResolver(new ApplicantFacts(
            new ProfileData(), preferences, [Entry(1, "What is your expected salary per month?", "7000")], Pdf, "Singapore"));

        Assert.Null(asked.Resolve(Field("What is your expected salary per month?", value: "8000")));
        Assert.Equal("7000", saved.Resolve(Field("What is your expected salary per month?"))?.Value);
    }

    [Fact]
    public void A_job_in_malaysia_keeps_the_myr_expected_salary()
    {
        var preferences = new JobPreferences { ExpectedMonthlySalary = 8000, ExpectedMonthlySalarySgd = 6500 };
        var resolver = new AnswerResolver(new ApplicantFacts(new ProfileData(), preferences, [], Pdf, "Kuala Lumpur, Malaysia"));

        Assert.Equal("8000", resolver.Resolve(Field("What is your expected salary per month?"))?.Value);
    }

    [Fact]
    public void The_profile_email_replaces_the_sites_preselected_one_when_it_is_an_option()
    {
        var resolver = Resolver();
        string[] emails = ["work@example.com", "aisha@example.com"];

        Assert.Equal("aisha@example.com", resolver.Resolve(Field("Email address", FieldKind.Select, emails, value: "work@example.com"))?.Value);
        Assert.Equal("aisha@example.com", resolver.Resolve(Field("Email address", value: "work@example.com"))?.Value);
        Assert.Equal("other@example.com", resolver.Resolve(Field("Email address", FieldKind.Select, ["other@example.com"], value: "other@example.com"))?.Value);
    }

    [Theory]
    [InlineData("How long is your notice period (month) ?", "1")]
    [InlineData("Notice period in weeks", "4")]
    [InlineData("What is your notice period (days)?", "30")]
    public void A_notice_period_asked_in_a_unit_is_a_bare_number_in_that_unit(string label, string expected)
    {
        Assert.Equal(expected, Resolver().Resolve(Field(label))?.Value);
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

        Assert.Equal("+60 11-111 1111", resolver.Resolve(Field("Mobile phone number", value: "+60 11-111 1111"))?.Value);
        Assert.Equal("+60 12-345 6789", resolver.Resolve(Field("Mobile phone number", value: "  "))?.Value);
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
    public void An_option_spelled_exactly_like_the_stored_answer_beats_one_that_only_normalises_the_same()
    {
        var start = Field("How soon could you start?", FieldKind.Radio, ["0-15 Days", "1 Month", "2 Months", ">2 Months"]);

        Assert.Equal(">2 Months", Resolver(Entry(1, "How soon could you start?", ">2 Months")).Resolve(start)?.Value);
        Assert.Equal("2 Months", Resolver(Entry(1, "How soon could you start?", "2 months")).Resolve(start)?.Value);
        Assert.Null(Resolver(Entry(1, "How soon could you start?", "> 2 months")).Resolve(start));
    }

    [Fact]
    public void A_number_picks_the_one_option_whose_range_holds_it()
    {
        string[] salaries = ["RM 1K", "RM 1.5K", "RM 7K", "RM 8K", "RM 10K", "RM 50K or more"];
        var eightThousand = new JobPreferences { ExpectedMonthlySalary = 8000 };
        var salaryResolver = new AnswerResolver(new ApplicantFacts(new ProfileData(), eightThousand, [], Pdf));
        string[] years = ["No experience", "Less than 1 year", "1-2 years", "3-5 years", "More than 5 years"];
        var resolver = Resolver(Entry(1, "Years of experience with SQL", "4"), Entry(2, "Years of experience with Go", "0"), Entry(3, "Years of experience with C#", "9"));

        Assert.Equal("RM 8K", salaryResolver.Resolve(Field("What's your expected monthly basic salary?", FieldKind.Select, salaries))?.Value);
        Assert.Equal("3-5 years", resolver.Resolve(Field("Years of experience with SQL", FieldKind.Select, years))?.Value);
        Assert.Equal("No experience", resolver.Resolve(Field("Years of experience with Go", FieldKind.Select, years))?.Value);
        Assert.Equal("More than 5 years", resolver.Resolve(Field("Years of experience with C#", FieldKind.Select, years))?.Value);
        Assert.Equal("RM 50K or more", AnswerResolver.Fit(Field("Salary", FieldKind.Select, salaries), "60000"));
    }

    [Fact]
    public void A_number_that_fits_no_option_or_two_of_them_is_asked()
    {
        string[] salaries = ["RM 8K", "RM 10K"];
        string[] overlapping = ["1-3 years", "3-5 years"];

        Assert.Null(Resolver().Resolve(Field("Expected salary", FieldKind.Select, salaries)));
        Assert.Null(AnswerResolver.Fit(Field("Years", FieldKind.Select, overlapping), "3"));
        Assert.Null(AnswerResolver.Fit(Field("Do you have a degree?", FieldKind.Radio, ["Yes", "No"]), "0"));
    }

    [Fact]
    public void A_stored_list_ticks_exactly_those_options_of_a_multi_select_field()
    {
        var databases = Field("Which databases have you used?", FieldKind.MultiSelect, ["MySQL", "Microsoft SQL", "Oracle", "PostgreSQL", "None of these"]);
        var resolver = Resolver(Entry(1, "Which databases have you used?", "PostgreSQL; Microsoft SQL"));

        var answer = resolver.Resolve(databases)!.Value;

        Assert.Equal("Microsoft SQL; PostgreSQL", answer);
        Assert.Equal(["Microsoft SQL", "PostgreSQL"], databases.Ticked(answer));
        Assert.Equal("MySQL; Oracle", AnswerResolver.Fit(databases, "oracle\nmysql"));
        Assert.Equal("MySQL; Oracle", AnswerResolver.Fit(databases, "Oracle, MySQL"));
        Assert.Null(AnswerResolver.Fit(databases, "Oracle; SQLite"));
    }

    [Fact]
    public void Salary_phrases_mean_the_expected_salary_but_a_current_salary_comes_from_the_bank()
    {
        var resolver = Resolver(Entry(1, "Current Salary", "7000"));

        Assert.Equal("9000", resolver.Resolve(Field("What's your expected monthly basic salary?"))?.Value);
        Assert.Equal("9000", resolver.Resolve(Field("Expected Salary"))?.Value);
        Assert.Equal("7000", resolver.Resolve(Field("Current Salary"))?.Value);
        Assert.Null(Resolver().Resolve(Field("Current Salary")));
    }

    [Fact]
    public void Prefilled_contact_fields_are_kept_and_empty_ones_are_asked()
    {
        var resolver = Resolver();
        var countryCode = Field("Phone country code", FieldKind.Select, ["Malaysia (+60)", "Singapore (+65)"], value: "Malaysia (+60)");

        Assert.Equal("Aisha", resolver.Resolve(Field("First name", value: "Aisha"))?.Value);
        Assert.Equal("Malaysia (+60)", resolver.Resolve(countryCode)?.Value);
        Assert.Null(resolver.Resolve(Field("First name")));
        Assert.Null(resolver.Resolve(Field("Last name")));
        Assert.Null(resolver.Resolve(countryCode with { Value = null }));
    }

    [Fact]
    public void A_checkbox_is_a_yes_or_no_question()
    {
        var resolver = Resolver(Entry(1, "I agree to the privacy policy", "Yes"));

        Assert.Equal("Yes", resolver.Resolve(Field("I agree to the privacy policy", FieldKind.Checkbox))?.Value);
    }
}
