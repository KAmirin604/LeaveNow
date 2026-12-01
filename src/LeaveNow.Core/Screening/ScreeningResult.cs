namespace LeaveNow.Core.Screening;

public enum RejectionRule
{
    ExcludedCompany,
    BannedKeyword,
    SalaryBelowFloor,
    TooManyYearsRequired,
}

/// <summary>Either <see cref="Passed"/> or <see cref="Rejected"/>; the private constructor keeps it that way.</summary>
public abstract record ScreeningResult
{
    public static readonly ScreeningResult Pass = new Passed();

    private ScreeningResult()
    {
    }

    public sealed record Passed : ScreeningResult;

    /// <param name="Reason">Stored on the job and shown on the Jobs page.</param>
    public sealed record Rejected(RejectionRule Rule, string Reason) : ScreeningResult;
}
