using LeaveNow.Core.Validation;

namespace LeaveNow.Core.Settings;

/// <summary>Single row (Id = 1). Drives free screening and common application answers.</summary>
public class JobPreferences
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public List<string> ExcludedCompanies { get; set; } = [];
    public List<string> BannedKeywords { get; set; } = [];
    public string SalaryCurrency { get; set; } = "MYR";
    public int? MinMonthlySalary { get; set; }
    public int? ExpectedMonthlySalary { get; set; }
    /// <summary>What forms for a job in Singapore are told; <see cref="ExpectedMonthlySalary"/> is in <see cref="SalaryCurrency"/>.</summary>
    public int? ExpectedMonthlySalarySgd { get; set; }
    public int? MaxYearsRequired { get; set; }
    public bool AllowOnSite { get; set; } = true;
    public bool AllowHybrid { get; set; } = true;
    public bool AllowRemote { get; set; } = true;
    public string NoticePeriod { get; set; } = "";

    public void Normalize()
    {
        ExcludedCompanies = TextLists.Clean(ExcludedCompanies);
        BannedKeywords = TextLists.Clean(BannedKeywords);
        SalaryCurrency = SalaryCurrency.Trim().ToUpperInvariant();
        NoticePeriod = NoticePeriod.Trim();
    }

    public ValidationErrors Validate()
    {
        var errors = new ValidationErrors();
        if (MinMonthlySalary < 0)
        {
            errors.Add("minMonthlySalary", "Must be zero or more.");
        }
        if (ExpectedMonthlySalary < 0)
        {
            errors.Add("expectedMonthlySalary", "Must be zero or more.");
        }
        if (ExpectedMonthlySalarySgd < 0)
        {
            errors.Add("expectedMonthlySalarySgd", "Must be zero or more.");
        }
        if (MaxYearsRequired is < 0 or > 50)
        {
            errors.Add("maxYearsRequired", "Must be between 0 and 50.");
        }
        if (!AllowOnSite && !AllowHybrid && !AllowRemote)
        {
            errors.Add("workMode", "Allow at least one of on-site, hybrid or remote.");
        }
        if (SalaryCurrency.Trim().Length != 3)
        {
            errors.Add("salaryCurrency", "Use a 3-letter currency code, for example MYR.");
        }
        return errors;
    }
}
