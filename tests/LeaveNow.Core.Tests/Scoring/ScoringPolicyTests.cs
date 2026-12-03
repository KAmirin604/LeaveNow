using LeaveNow.Core.Jobs;
using LeaveNow.Core.Scoring;

namespace LeaveNow.Core.Tests.Scoring;

public class ScoringPolicyTests
{
    private const int Cutoff = 50;
    private const int Threshold = 70;

    [Fact]
    public void A_quick_score_below_the_cutoff_decides_alone()
    {
        Assert.False(ScoringPolicy.NeedsFullScore(49, Cutoff));
        Assert.Equal(new ScoringDecision(JobStatus.BelowThreshold, 49), ScoringPolicy.Decide(49, fullTotal: null, Cutoff, Threshold));
    }

    [Fact]
    public void A_quick_score_at_the_cutoff_needs_a_full_score()
    {
        Assert.True(ScoringPolicy.NeedsFullScore(50, Cutoff));
        Assert.Throws<ArgumentException>(() => ScoringPolicy.Decide(50, fullTotal: null, Cutoff, Threshold));
    }

    [Theory]
    [InlineData(50, JobStatus.BelowThreshold)]
    [InlineData(69, JobStatus.BelowThreshold)]
    [InlineData(70, JobStatus.Scored)]
    public void The_full_total_decides_against_the_threshold(int fullTotal, JobStatus expected)
    {
        Assert.Equal(new ScoringDecision(expected, fullTotal), ScoringPolicy.Decide(80, fullTotal, Cutoff, Threshold));
    }
}
