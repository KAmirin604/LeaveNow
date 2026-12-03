using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Scoring;

/// <param name="Score">The score that decided the status: the quick score below the cutoff, otherwise the full total.</param>
public sealed record ScoringDecision(JobStatus Status, int Score);

/// <summary>Design §4 step 3: the quick score alone decides below the screening cutoff; otherwise the full score decides against the threshold.</summary>
public static class ScoringPolicy
{
    public static bool NeedsFullScore(int quickScore, int screeningCutoff) => quickScore >= screeningCutoff;

    public static ScoringDecision Decide(int quickScore, int? fullTotal, int screeningCutoff, int scoreThreshold)
    {
        if (!NeedsFullScore(quickScore, screeningCutoff))
        {
            return new ScoringDecision(JobStatus.BelowThreshold, quickScore);
        }

        if (fullTotal is not { } total)
        {
            throw new ArgumentException($"A quick score of {quickScore} needs a full score to decide.", nameof(fullTotal));
        }

        return new ScoringDecision(total >= scoreThreshold ? JobStatus.Scored : JobStatus.BelowThreshold, total);
    }
}
