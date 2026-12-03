namespace LeaveNow.Core.Scoring;

public enum ScoreStage
{
    Quick,
    Full,
}

/// <summary>How well the job fits each part of the profile, each from 0 to 100.</summary>
public sealed record ScoreBreakdown(int Skills, int Seniority, int Domain, int LocationSalary)
{
    public bool IsInRange() => new[] { Skills, Seniority, Domain, LocationSalary }.All(part => part is >= 0 and <= 100);
}

/// <summary>The cheap first pass that drops clear misfits (design §4 step 3).</summary>
public sealed record QuickScore(int Score, string Model);

/// <param name="TopMatches">What fits best, at most three.</param>
public sealed record FullScore(ScoreBreakdown Breakdown, IReadOnlyList<string> TopMatches, IReadOnlyList<string> MissingSkills, string Model)
{
    /// <summary>LeaveNow computes the total rather than asking Claude for it, so it always agrees with the breakdown.</summary>
    public int Total => ScoreWeights.Default.Total(Breakdown);
}
