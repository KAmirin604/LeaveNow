using LeaveNow.Core.Jobs;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Screening;
using LeaveNow.Core.Sites;

namespace LeaveNow.Core.Tests.Jobs;

public class JobPostingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static JobSummary Listing() => new(
        "li-1", "Backend Developer", "Acme Sdn Bhd", "Kuala Lumpur", "https://www.linkedin.com/jobs/view/1",
        "RM 8,000 - 9,000 per month", Now.AddDays(-2));

    private static JobPosting Discovered() => JobPosting.Discover(JobSource.LinkedIn, Listing(), savedSearchId: 7, Now);

    [Fact]
    public void New_job_starts_as_discovered_with_no_score()
    {
        var job = new JobPosting { ExternalId = "1", Title = "Dev", Company = "Acme", Url = "https://example.com/1" };

        Assert.Equal(JobStatus.Discovered, job.Status);
        Assert.Null(job.Score);
    }

    [Fact]
    public void Discover_copies_the_listing_and_computes_the_dedupe_key()
    {
        var job = Discovered();

        Assert.Equal(JobSource.LinkedIn, job.Source);
        Assert.Equal("li-1", job.ExternalId);
        Assert.Equal("Backend Developer", job.Title);
        Assert.Equal("Acme Sdn Bhd", job.Company);
        Assert.Equal("Kuala Lumpur", job.Location);
        Assert.Equal("https://www.linkedin.com/jobs/view/1", job.Url);
        Assert.Equal("RM 8,000 - 9,000 per month", job.SalaryText);
        Assert.Equal(Now.AddDays(-2), job.PostedAt);
        Assert.Equal(7, job.SavedSearchId);
        Assert.Equal("backend developer|acme", job.DedupeKey);
        Assert.Equal(Now, job.DiscoveredAt);
        Assert.Equal(JobStatus.Discovered, job.Status);
        Assert.Null(job.DetailsFetchedAt);
    }

    [Fact]
    public void ApplyDetails_fills_the_listing_and_keeps_the_results_page_salary_when_the_listing_has_none()
    {
        var job = Discovered();

        job.ApplyDetails(new JobDetails("Build APIs.", ApplyType.InSite), Now.AddMinutes(1));

        Assert.Equal("Build APIs.", job.Description);
        Assert.Equal(ApplyType.InSite, job.ApplyType);
        Assert.Equal("RM 8,000 - 9,000 per month", job.SalaryText);
        Assert.Equal("Kuala Lumpur", job.Location);
        Assert.Equal(Now.AddMinutes(1), job.DetailsFetchedAt);
    }

    [Theory]
    [InlineData(JobStatus.Screened)]
    [InlineData(JobStatus.Rejected)]
    public void A_discovered_job_can_be_screened_or_rejected(JobStatus next)
    {
        var job = Discovered();

        job.MoveTo(next);

        Assert.Equal(next, job.Status);
    }

    [Theory]
    [InlineData(JobStatus.Discovered)]
    [InlineData(JobStatus.Scored)]
    [InlineData(JobStatus.Applied)]
    public void Other_moves_from_discovered_are_refused(JobStatus next)
    {
        var job = Discovered();

        Assert.Throws<InvalidOperationException>(() => job.MoveTo(next));
        Assert.Equal(JobStatus.Discovered, job.Status);
    }

    [Fact]
    public void Reject_stores_the_reason()
    {
        var job = Discovered();

        job.Reject("Excluded company: Acme");

        Assert.Equal(JobStatus.Rejected, job.Status);
        Assert.Equal("Excluded company: Acme", job.RejectReason);
    }

    [Fact]
    public void A_screened_job_cannot_be_rejected_by_screening_again()
    {
        var job = Discovered();
        job.MoveTo(JobStatus.Screened);

        Assert.Throws<InvalidOperationException>(() => job.Reject("Banned keyword: Mandarin"));
        Assert.Null(job.RejectReason);
    }

    [Fact]
    public void A_passing_screen_moves_the_job_to_screened()
    {
        var job = Discovered();

        job.ApplyScreening(ScreeningResult.Pass);

        Assert.Equal(JobStatus.Screened, job.Status);
        Assert.Null(job.RejectReason);
    }

    [Theory]
    [InlineData(JobStatus.Scored, 75)]
    [InlineData(JobStatus.BelowThreshold, 40)]
    public void A_screened_job_takes_the_status_and_score_scoring_decided(JobStatus status, int score)
    {
        var job = Discovered();
        job.MoveTo(JobStatus.Screened);

        job.ApplyScoring(new ScoringDecision(status, score));

        Assert.Equal(status, job.Status);
        Assert.Equal(score, job.Score);
    }

    [Fact]
    public void A_rejected_job_can_never_be_scored()
    {
        var job = Discovered();
        job.Reject("Excluded company: Acme");

        Assert.Throws<InvalidOperationException>(() => job.ApplyScoring(new ScoringDecision(JobStatus.Scored, 90)));
        Assert.Equal(JobStatus.Rejected, job.Status);
        Assert.Null(job.Score);
    }

    [Fact]
    public void A_failing_screen_rejects_the_job_with_its_reason()
    {
        var job = Discovered();

        job.ApplyScreening(new ScreeningResult.Rejected(RejectionRule.BannedKeyword, "Banned keyword: Mandarin"));

        Assert.Equal(JobStatus.Rejected, job.Status);
        Assert.Equal("Banned keyword: Mandarin", job.RejectReason);
    }
}
