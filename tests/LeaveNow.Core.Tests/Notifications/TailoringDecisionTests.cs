using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;

namespace LeaveNow.Core.Tests.Notifications;

public class TailoringDecisionTests
{
    [Fact]
    public void Cancel_works_on_a_tailored_job_retry_goes_back_to_the_failed_step_and_i_applied_ends_needs_manual()
    {
        Assert.Equal(JobStatus.Declined, JobDecision.Decide(JobStatus.Tailored, JobChoice.Cancel, JobStatus.Approved));
        Assert.Equal(JobStatus.Approved, JobDecision.Decide(JobStatus.Failed, JobChoice.Retry, JobStatus.Approved));
        Assert.Equal(JobStatus.Tailored, JobDecision.Decide(JobStatus.Failed, JobChoice.Retry, JobStatus.Tailored));
        Assert.Equal(JobStatus.Applied, JobDecision.Decide(JobStatus.NeedsManual, JobChoice.Applied, null));
        Assert.Null(JobDecision.Decide(JobStatus.Applied, JobChoice.Applied, null));
        Assert.Null(JobDecision.Decide(JobStatus.Declined, JobChoice.Cancel, JobStatus.Approved));
        Assert.Null(JobDecision.Decide(JobStatus.Approved, JobChoice.Retry, JobStatus.Approved));
        Assert.Null(JobDecision.Decide(JobStatus.Notified, JobChoice.Cancel, JobStatus.Approved));
        Assert.Null(JobDecision.Decide(JobStatus.Tailored, JobChoice.Go, JobStatus.Approved));
    }

    [Theory]
    [InlineData("cancel:12", JobChoice.Cancel)]
    [InlineData("retry:12", JobChoice.Retry)]
    public void Cancel_and_retry_buttons_round_trip(string data, JobChoice choice)
    {
        var parsed = CallbackData.Parse(data);

        Assert.Equal(new CallbackData(choice, 12), parsed);
        Assert.Equal(data, parsed!.ToString());
    }

    [Fact]
    public void A_tailored_caption_lists_missing_skills_and_offers_cancel()
    {
        var message = new TailoredResumeMessage(7, "Backend <Developer>", "Acme", JobStatus.Tailored, ["Kubernetes"], []);

        var caption = message.ToCaption();

        Assert.StartsWith("<b>Resume for Backend &lt;Developer&gt;</b>\nAcme", caption);
        Assert.Contains("Missing skills (reported, not added):\n- Kubernetes", caption);
        Assert.Contains("Tap Cancel", caption);
        Assert.Equal(new CallbackData(JobChoice.Cancel, 7), message.Button);
    }

    [Fact]
    public void A_company_site_caption_says_to_apply_there_and_offers_no_cancel()
    {
        var message = new TailoredResumeMessage(7, "Backend Developer", "Acme", JobStatus.Tailored, [], [], AppliesOnCompanySite: true);

        var caption = message.ToCaption();

        Assert.Contains("company's website", caption);
        Assert.DoesNotContain("Cancel", caption);
        Assert.Null(message.Button);
    }

    [Fact]
    public void A_failed_caption_lists_the_claims_and_offers_retry()
    {
        var message = new TailoredResumeMessage(7, "Backend Developer", "Acme", JobStatus.Failed, [], ["Led a team of ten (profile says four)"]);

        var caption = message.ToCaption();

        Assert.Contains("- Led a team of ten (profile says four)", caption);
        Assert.Contains("Retry", caption);
        Assert.Equal(new CallbackData(JobChoice.Retry, 7), message.Button);
    }

    [Fact]
    public void A_caption_always_fits_telegrams_limit_and_an_answered_one_has_no_button()
    {
        var many = Enumerable.Range(1, 60).Select(i => $"Claim number {i} that is fairly long so the list overflows the caption").ToList();
        var message = new TailoredResumeMessage(7, new string('T', 500), "Acme", JobStatus.Declined, many, many);

        Assert.True(message.ToCaption().Length <= TailoredResumeMessage.MaxLength);
        Assert.True(message.ToCaption("Declined").Length <= TailoredResumeMessage.MaxLength);
        Assert.Null(message.Button);
    }
}
