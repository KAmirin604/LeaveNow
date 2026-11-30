namespace LeaveNow.Infrastructure.Options;

public class PipelineOptions
{
    public const string Section = "Pipeline";

    public int ScoreThreshold { get; set; } = 70;
    public int ScreeningCutoff { get; set; } = 50;
    public int DailyApplyCap { get; set; } = 10;
    public int ScanIntervalMinHours { get; set; } = 2;
    public int ScanIntervalMaxHours { get; set; } = 4;
    /// <summary>Folder for the saved Chrome login profile used by Playwright.</summary>
    public string BrowserProfileDir { get; set; } = "data/browser-profile";
}
