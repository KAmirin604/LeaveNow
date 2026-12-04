namespace LeaveNow.Infrastructure.Options;

public class PipelineOptions
{
    public const string Section = "Pipeline";

    public int ScoreThreshold { get; set; } = 70;
    public int ScreeningCutoff { get; set; } = 50;
    public int DailyApplyCap { get; set; } = 10;
    /// <summary>How long after the tailored PDF is sent the user can still tap Cancel before applying starts.</summary>
    public TimeSpan ApplyCancelWindow { get; set; } = TimeSpan.FromMinutes(15);
    /// <summary>The wait after one application before the next form opens is random between these two.</summary>
    public TimeSpan ApplyMinGap { get; set; } = TimeSpan.FromMinutes(3);
    public TimeSpan ApplyMaxGap { get; set; } = TimeSpan.FromMinutes(8);
}
