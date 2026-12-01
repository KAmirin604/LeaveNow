using System.Globalization;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Text;

namespace LeaveNow.Core.Screening;

/// <summary>
/// The free, no-AI screen (design §4 step 2). Rules run in order and the first match wins, so the stored reason names
/// one cause. A rule that can't tell (no salary shown, another currency, no years found) never rejects.
/// </summary>
public static class JobScreener
{
    public static ScreeningResult Screen(JobPosting job, JobPreferences preferences)
    {
        var company = JobDedupe.CompanyKey(job.Company);
        foreach (var excluded in preferences.ExcludedCompanies)
        {
            if (WordText.ContainsPhrase(company, JobDedupe.CompanyKey(excluded)))
            {
                return new ScreeningResult.Rejected(RejectionRule.ExcludedCompany, $"Excluded company: {excluded}");
            }
        }

        var text = $"{job.Title}\n{job.Description}";
        foreach (var keyword in preferences.BannedKeywords)
        {
            if (WordText.ContainsPhrase(text, keyword))
            {
                return new ScreeningResult.Rejected(RejectionRule.BannedKeyword, $"Banned keyword: {keyword}");
            }
        }

        if (preferences.MinMonthlySalary is { } floor
            && SalaryParser.ParseMonthly(job.SalaryText, preferences.SalaryCurrency) is { } salary
            && salary.Currency == preferences.SalaryCurrency
            && salary.MaxMonthly < floor)
        {
            return new ScreeningResult.Rejected(
                RejectionRule.SalaryBelowFloor,
                string.Create(CultureInfo.InvariantCulture, $"Salary below {preferences.SalaryCurrency} {floor:N0}/month: {job.SalaryText}"));
        }

        if (preferences.MaxYearsRequired is { } maxYears
            && RequiredYearsParser.Parse(job.Description) is { } years
            && years > maxYears)
        {
            return new ScreeningResult.Rejected(RejectionRule.TooManyYearsRequired, $"Asks for {years}+ years (your max is {maxYears})");
        }

        return ScreeningResult.Pass;
    }
}
