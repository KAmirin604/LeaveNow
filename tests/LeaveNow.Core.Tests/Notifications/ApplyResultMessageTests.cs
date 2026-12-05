using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;

namespace LeaveNow.Core.Tests.Notifications;

public class ApplyResultMessageTests
{
    private static ApplyResultMessage Unconfirmed(JobStatus status) =>
        new(7, "Backend Developer", "Acme", "https://www.linkedin.com/jobs/view/42/", "LinkedIn", ApplyOutcome.Unconfirmed, status, "After Submit the page was still the review step.");

    [Fact]
    public void An_unconfirmed_submit_asks_the_user_to_check_the_site_and_offers_i_applied()
    {
        var message = Unconfirmed(JobStatus.NeedsManual);

        var caption = message.ToCaption();

        Assert.StartsWith("<b>Check this application: Backend Developer</b>", caption);
        Assert.Contains("still the review step", caption);
        Assert.Contains("It won't be submitted again. Check LinkedIn", caption);
        Assert.Equal(new CallbackData(JobChoice.Applied, 7), message.Button);
        Assert.Null(Unconfirmed(JobStatus.Applied).Button);
    }
}
