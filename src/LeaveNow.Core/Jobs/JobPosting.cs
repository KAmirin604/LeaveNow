using LeaveNow.Core.Scoring;
using LeaveNow.Core.Screening;
using LeaveNow.Core.Sites;

namespace LeaveNow.Core.Jobs;

public class JobPosting
{
    public int Id { get; set; }
    public JobSource Source { get; set; }
    /// <summary>The site's own job ID. Unique together with <see cref="Source"/>.</summary>
    public required string ExternalId { get; set; }
    public required string Title { get; set; }
    public required string Company { get; set; }
    public string? Location { get; set; }
    public required string Url { get; set; }
    /// <summary>Salary exactly as the site shows it, or null when the listing shows none.</summary>
    public string? SalaryText { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public string Description { get; set; } = "";
    public ApplyType ApplyType { get; set; }

    /// <summary>Changes only through <see cref="MoveTo"/>, so every change follows <see cref="JobStatusTransitions"/>.</summary>
    public JobStatus Status { get; private set; } = JobStatus.Discovered;
    /// <summary>Why screening rejected the job. Null unless <see cref="Status"/> is Rejected.</summary>
    public string? RejectReason { get; private set; }
    /// <summary>Why the last step failed. Null unless <see cref="Status"/> is Failed.</summary>
    public string? FailReason { get; private set; }
    /// <summary>Where Retry takes the job: the status its failed step starts from. Null unless <see cref="Status"/> is Failed.</summary>
    public JobStatus? RetryTo { get; private set; }
    /// <summary>The score that decided the status (see <see cref="ScoringDecision"/>); null until the job is scored.</summary>
    public int? Score { get; private set; }
    /// <summary>The saved search that found the job; null once that search is deleted.</summary>
    public int? SavedSearchId { get; set; }
    /// <summary>See <see cref="JobDedupe.Key"/>.</summary>
    public string DedupeKey { get; set; } = "";
    public DateTimeOffset DiscoveredAt { get; set; }
    /// <summary>When the listing page was read; null until then.</summary>
    public DateTimeOffset? DetailsFetchedAt { get; set; }

    public static JobPosting Discover(JobSource source, JobSummary summary, int savedSearchId, DateTimeOffset now) => new()
    {
        Source = source,
        ExternalId = summary.ExternalId,
        Title = summary.Title,
        Company = summary.Company,
        Location = summary.Location,
        Url = summary.Url,
        SalaryText = summary.SalaryText,
        PostedAt = summary.PostedAt,
        SavedSearchId = savedSearchId,
        DedupeKey = JobDedupe.Key(summary.Title, summary.Company),
        DiscoveredAt = now,
    };

    public void ApplyDetails(JobDetails details, DateTimeOffset now)
    {
        Description = details.Description;
        ApplyType = details.ApplyType;
        SalaryText = details.SalaryText ?? SalaryText;
        Location = details.Location ?? Location;
        DetailsFetchedAt = now;
    }

    public void MoveTo(JobStatus next)
    {
        if (!JobStatusTransitions.CanMove(Status, next))
        {
            throw new InvalidOperationException($"A job can't move from {Status} to {next}.");
        }

        Status = next;
        if (next != JobStatus.Failed)
        {
            FailReason = null;
            RetryTo = null;
        }
    }

    /// <summary>Tailoring fails while Approved and is retried from there; applying fails while Applying and is retried from Tailored.</summary>
    public void Fail(string reason)
    {
        var retryTo = Status == JobStatus.Applying ? JobStatus.Tailored : JobStatus.Approved;
        MoveTo(JobStatus.Failed);
        FailReason = reason;
        RetryTo = retryTo;
    }

    public void Reject(string reason)
    {
        MoveTo(JobStatus.Rejected);
        RejectReason = reason;
    }

    public void ApplyScreening(ScreeningResult result)
    {
        if (result is ScreeningResult.Rejected rejected)
        {
            Reject(rejected.Reason);
        }
        else
        {
            MoveTo(JobStatus.Screened);
        }
    }

    public void ApplyScoring(ScoringDecision decision)
    {
        MoveTo(decision.Status);
        Score = decision.Score;
    }
}
