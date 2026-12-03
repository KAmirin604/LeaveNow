namespace LeaveNow.Core.Scoring;

/// <summary>How much each part of a <see cref="ScoreBreakdown"/> counts towards the total.</summary>
public sealed record ScoreWeights(int Skills, int Seniority, int Domain, int LocationSalary)
{
    public static readonly ScoreWeights Default = new(Skills: 40, Seniority: 25, Domain: 15, LocationSalary: 20);

    public int Sum => Skills + Seniority + Domain + LocationSalary;

    /// <summary>The weighted average, rounded half away from zero.</summary>
    public int Total(ScoreBreakdown breakdown)
    {
        var weighted = Skills * breakdown.Skills
            + Seniority * breakdown.Seniority
            + Domain * breakdown.Domain
            + LocationSalary * breakdown.LocationSalary;
        return (int)Math.Round(weighted / (double)Sum, MidpointRounding.AwayFromZero);
    }
}
