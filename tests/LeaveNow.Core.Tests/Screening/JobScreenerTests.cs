using LeaveNow.Core.Jobs;
using LeaveNow.Core.Screening;
using LeaveNow.Core.Settings;

namespace LeaveNow.Core.Tests.Screening;

public class JobScreenerTests
{
    private static JobPosting Job(
        string title = "Backend Developer",
        string company = "Acme Sdn Bhd",
        string? salary = null,
        string description = "Build APIs in C#.") => new()
    {
        ExternalId = "1",
        Title = title,
        Company = company,
        Url = "https://example.com/1",
        SalaryText = salary,
        Description = description,
    };

    private static ScreeningResult.Rejected Rejected(ScreeningResult result) => Assert.IsType<ScreeningResult.Rejected>(result);

    [Fact]
    public void Passes_when_no_rule_matches()
    {
        var preferences = new JobPreferences
        {
            ExcludedCompanies = ["Globex"],
            BannedKeywords = ["Mandarin"],
            MinMonthlySalary = 5000,
            MaxYearsRequired = 5,
        };

        Assert.IsType<ScreeningResult.Passed>(JobScreener.Screen(Job(salary: "RM 6,000 per month"), preferences));
    }

    [Fact]
    public void Rejects_an_excluded_company_whatever_its_legal_suffix()
    {
        var result = Rejected(JobScreener.Screen(Job(company: "ACME (M) SDN. BHD."), new JobPreferences { ExcludedCompanies = ["Acme Sdn Bhd"] }));

        Assert.Equal(RejectionRule.ExcludedCompany, result.Rule);
        Assert.Equal("Excluded company: Acme Sdn Bhd", result.Reason);
    }

    [Fact]
    public void An_excluded_name_matches_whole_words_of_the_company()
    {
        var preferences = new JobPreferences { ExcludedCompanies = ["Acme"] };

        Assert.IsType<ScreeningResult.Rejected>(JobScreener.Screen(Job(company: "Acme Technologies Sdn Bhd"), preferences));
        Assert.IsType<ScreeningResult.Passed>(JobScreener.Screen(Job(company: "Acmes Bhd"), preferences));
    }

    [Fact]
    public void Rejects_a_banned_keyword_in_the_title_or_description()
    {
        var preferences = new JobPreferences { BannedKeywords = ["Mandarin"] };

        var inDescription = Rejected(JobScreener.Screen(Job(description: "Mandarin speaking candidates preferred."), preferences));
        var inTitle = Rejected(JobScreener.Screen(Job(title: "Backend Developer (Mandarin)"), preferences));

        Assert.Equal("Banned keyword: Mandarin", inDescription.Reason);
        Assert.Equal(RejectionRule.BannedKeyword, inTitle.Rule);
    }

    [Fact]
    public void Banned_keywords_match_whole_words_only()
    {
        var result = JobScreener.Screen(Job(description: "Join our International team."), new JobPreferences { BannedKeywords = ["intern"] });

        Assert.IsType<ScreeningResult.Passed>(result);
    }

    [Fact]
    public void Rejects_a_salary_whose_top_is_below_the_floor()
    {
        var result = Rejected(JobScreener.Screen(Job(salary: "RM 5,000 - 6,000 per month"), new JobPreferences { MinMonthlySalary = 8000 }));

        Assert.Equal(RejectionRule.SalaryBelowFloor, result.Rule);
        Assert.Equal("Salary below MYR 8,000/month: RM 5,000 - 6,000 per month", result.Reason);
    }

    [Theory]
    [InlineData("RM 7,000 - 9,000 per month")]
    [InlineData((string?)null)]
    [InlineData("Competitive")]
    [InlineData("USD 3,000 per month")]
    public void Passes_a_salary_that_reaches_the_floor_or_cannot_be_compared(string? salary)
    {
        Assert.IsType<ScreeningResult.Passed>(JobScreener.Screen(Job(salary: salary), new JobPreferences { MinMonthlySalary = 8000 }));
    }

    [Fact]
    public void Rejects_when_more_years_are_required_than_the_max()
    {
        var result = Rejected(JobScreener.Screen(Job(description: "At least 8 years of experience with .NET."), new JobPreferences { MaxYearsRequired = 5 }));

        Assert.Equal(RejectionRule.TooManyYearsRequired, result.Rule);
        Assert.Equal("Asks for 8+ years (your max is 5)", result.Reason);
    }

    [Fact]
    public void Passes_when_the_required_years_equal_the_max()
    {
        var result = JobScreener.Screen(Job(description: "5+ years of experience."), new JobPreferences { MaxYearsRequired = 5 });

        Assert.IsType<ScreeningResult.Passed>(result);
    }

    [Fact]
    public void The_first_matching_rule_wins()
    {
        var preferences = new JobPreferences { ExcludedCompanies = ["Acme"], BannedKeywords = ["C#"] };

        Assert.Equal(RejectionRule.ExcludedCompany, Rejected(JobScreener.Screen(Job(), preferences)).Rule);
    }
}
