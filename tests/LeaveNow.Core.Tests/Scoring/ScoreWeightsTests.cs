using LeaveNow.Core.Scoring;

namespace LeaveNow.Core.Tests.Scoring;

public class ScoreWeightsTests
{
    [Fact]
    public void The_default_weights_add_up_to_100()
    {
        Assert.Equal(new ScoreWeights(Skills: 40, Seniority: 25, Domain: 15, LocationSalary: 20), ScoreWeights.Default);
        Assert.Equal(100, ScoreWeights.Default.Sum);
    }

    [Fact]
    public void The_full_total_is_the_weighted_average_rounded_half_up()
    {
        // 0.40 * 80 + 0.25 * 70 + 0.15 * 60 + 0.20 * 90 = 32 + 17.5 + 9 + 18 = 76.5
        var full = new FullScore(new ScoreBreakdown(Skills: 80, Seniority: 70, Domain: 60, LocationSalary: 90), [], [], "model");

        Assert.Equal(77, full.Total);
    }

    [Fact]
    public void Each_part_counts_by_its_weight()
    {
        Assert.Equal(40, ScoreWeights.Default.Total(new ScoreBreakdown(100, 0, 0, 0)));
        Assert.Equal(25, ScoreWeights.Default.Total(new ScoreBreakdown(0, 100, 0, 0)));
        Assert.Equal(15, ScoreWeights.Default.Total(new ScoreBreakdown(0, 0, 100, 0)));
        Assert.Equal(20, ScoreWeights.Default.Total(new ScoreBreakdown(0, 0, 0, 100)));
    }
}
