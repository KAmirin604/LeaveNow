namespace LeaveNow.Core.Applying;

public enum ApplyOutcome
{
    Applied,
    Failed,
    /// <summary>The form is off the site, so the user applies themselves.</summary>
    NeedsManual,
    /// <summary>A required question had no answer; it was asked and the form was closed unsent.</summary>
    NeedsAnswer,
    /// <summary>The form was filled and left unsent because the site is dry-run only.</summary>
    DryRun,
    /// <summary>Submit was pressed but success never showed; the user checks the site (milestone 6b decision 4).</summary>
    Unconfirmed,
    /// <summary>Interrupted, such as by a restart, so the form restarts from the beginning (design §7).</summary>
    Cancelled,
}

/// <summary>One try at applying to a job (design §5, milestone 6 decision 3).</summary>
public class ApplicationAttempt
{
    public int Id { get; set; }
    public int JobPostingId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    /// <summary>Null while the attempt runs.</summary>
    public DateTimeOffset? FinishedAt { get; private set; }
    /// <summary>Null while the attempt runs.</summary>
    public ApplyOutcome? Outcome { get; private set; }
    public string? Error { get; private set; }
    /// <summary>Absolute path of <c>data/screenshots/{jobId}-{attemptId}.png</c>, when there is one.</summary>
    public string? ScreenshotPath { get; set; }
    public bool DryRun { get; set; }
    /// <summary>The earliest time the next form may be opened. Null when this attempt opened no form.</summary>
    public DateTimeOffset? NextApplyAt { get; private set; }
    /// <summary>When its result went to Telegram; null until then, which makes the table the result outbox.</summary>
    public DateTimeOffset? NotifiedAt { get; set; }
    /// <summary>Saved just before Submit is pressed. An attempt cut off after this may have been sent, so it is never retried (milestone 6b decision 4).</summary>
    public DateTimeOffset? SubmitPressedAt { get; set; }

    public static ApplicationAttempt Start(int jobId, bool dryRun, DateTimeOffset now) => new()
    {
        JobPostingId = jobId,
        StartedAt = now,
        DryRun = dryRun,
    };

    public void Finish(ApplyOutcome outcome, DateTimeOffset now, string? error = null, DateTimeOffset? nextApplyAt = null)
    {
        Outcome = outcome;
        FinishedAt = now;
        Error = error;
        NextApplyAt = nextApplyAt;
    }

    /// <summary>Real applications count toward the daily cap: neither a dry run nor a job handed to the user.</summary>
    public bool CountsTowardCap => !DryRun && Outcome != ApplyOutcome.NeedsManual;

    /// <summary>The outcomes Telegram reports. A question is sent instead of a NeedsAnswer attempt; a cancelled one restarts quietly.</summary>
    public static readonly ApplyOutcome?[] ReportedOutcomes = [ApplyOutcome.Applied, ApplyOutcome.Failed, ApplyOutcome.DryRun, ApplyOutcome.NeedsManual, ApplyOutcome.Unconfirmed];
}
