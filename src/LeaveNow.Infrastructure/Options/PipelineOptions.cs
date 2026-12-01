namespace LeaveNow.Infrastructure.Options;

public class PipelineOptions
{
    public const string Section = "Pipeline";

    public int ScoreThreshold { get; set; } = 70;
    public int ScreeningCutoff { get; set; } = 50;
    public int DailyApplyCap { get; set; } = 10;
}
