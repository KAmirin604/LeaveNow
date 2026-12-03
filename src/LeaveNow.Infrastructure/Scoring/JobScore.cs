using LeaveNow.Core.Scoring;

namespace LeaveNow.Infrastructure.Scoring;

/// <summary>One stored score for a job: at most one Quick and one Full row per job.</summary>
public class JobScore
{
    public int Id { get; set; }
    public int JobPostingId { get; set; }
    public ScoreStage Stage { get; set; }
    /// <summary>The quick score, or the full score's weighted total.</summary>
    public int Score { get; set; }
    /// <summary>Null for a quick score.</summary>
    public ScoreBreakdown? Breakdown { get; set; }
    public List<string> TopMatches { get; set; } = [];
    public List<string> MissingSkills { get; set; } = [];
    public string Model { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }

    public static JobScore Quick(int jobPostingId, QuickScore quick, DateTimeOffset now) => new()
    {
        JobPostingId = jobPostingId,
        Stage = ScoreStage.Quick,
        Score = quick.Score,
        Model = quick.Model,
        CreatedAt = now,
    };

    public static JobScore Full(int jobPostingId, FullScore full, DateTimeOffset now) => new()
    {
        JobPostingId = jobPostingId,
        Stage = ScoreStage.Full,
        Score = full.Total,
        Breakdown = full.Breakdown,
        TopMatches = [.. full.TopMatches],
        MissingSkills = [.. full.MissingSkills],
        Model = full.Model,
        CreatedAt = now,
    };
}
