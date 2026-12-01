using LeaveNow.Core.Settings;

namespace LeaveNow.Core.Tests.Settings;

public class JobPreferencesTests
{
    [Fact]
    public void Defaults_are_valid()
    {
        Assert.True(new JobPreferences().Validate().IsValid);
    }

    [Fact]
    public void Normalize_trims_and_dedupes_lists_case_insensitively_keeping_first_spelling()
    {
        var prefs = new JobPreferences
        {
            ExcludedCompanies = [" Acme ", "acme", "", "Globex"],
            BannedKeywords = ["Intern", " intern", "Mandarin required"],
            SalaryCurrency = " myr ",
            NoticePeriod = " 1 month ",
        };

        prefs.Normalize();

        Assert.Equal(["Acme", "Globex"], prefs.ExcludedCompanies);
        Assert.Equal(["Intern", "Mandarin required"], prefs.BannedKeywords);
        Assert.Equal("MYR", prefs.SalaryCurrency);
        Assert.Equal("1 month", prefs.NoticePeriod);
    }

    [Fact]
    public void Rejects_negative_salaries_and_out_of_range_years()
    {
        var errors = new JobPreferences { MinMonthlySalary = -1, ExpectedMonthlySalary = -5, MaxYearsRequired = 51 }.Validate();

        Assert.Contains("minMonthlySalary", errors.Keys);
        Assert.Contains("expectedMonthlySalary", errors.Keys);
        Assert.Contains("maxYearsRequired", errors.Keys);
    }

    [Fact]
    public void Requires_at_least_one_work_mode()
    {
        var errors = new JobPreferences { AllowOnSite = false, AllowHybrid = false, AllowRemote = false }.Validate();

        Assert.Contains("workMode", errors.Keys);
    }

    [Fact]
    public void Requires_a_three_letter_currency()
    {
        Assert.Contains("salaryCurrency", new JobPreferences { SalaryCurrency = "RM" }.Validate().Keys);
    }
}
