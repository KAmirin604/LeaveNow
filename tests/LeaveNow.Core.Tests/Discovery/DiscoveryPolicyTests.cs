using LeaveNow.Core.Discovery;
using LeaveNow.Core.Sites;
using LeaveNow.Tests;

namespace LeaveNow.Core.Tests.Discovery;

public class DiscoveryPolicyTests
{
    private static readonly DiscoveryPolicy Policy = new();

    [Theory]
    [InlineData(0.0, 1)]
    [InlineData(0.5, 2)]
    [InlineData(0.999, 3)]
    public void Reads_one_to_three_result_pages(double random, int pages)
    {
        Assert.Equal(pages, Policy.PagesToRead(new FixedRandom(random)));
    }

    [Theory]
    [InlineData(0.0, 5)]
    [InlineData(0.5, 10)]
    public void Pauses_5_to_15_seconds_before_a_page_load(double random, int seconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(seconds), Policy.NextPageDelay(new FixedRandom(random)));
    }

    [Fact]
    public void Scans_again_2_to_4_hours_later()
    {
        Assert.Equal(TimeSpan.FromHours(3), Policy.NextScanDelay(new FixedRandom(0.5)));
    }

    [Fact]
    public void Pause_rules_follow_the_design()
    {
        Assert.Equal(new PauseRule(SitePauseReason.Captcha, 1, TimeSpan.FromHours(24)), Policy.PauseRuleFor(SiteProblem.Captcha));
        Assert.Equal(new PauseRule(SitePauseReason.LoggedOut, 1, null), Policy.PauseRuleFor(SiteProblem.LoggedOut));
        Assert.Equal(new PauseRule(SitePauseReason.RepeatedFailures, 3, null), Policy.PauseRuleFor(SiteProblem.PageFailed));
    }
}
