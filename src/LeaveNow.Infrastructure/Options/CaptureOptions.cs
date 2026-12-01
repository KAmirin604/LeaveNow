namespace LeaveNow.Infrastructure.Options;

public class CaptureOptions
{
    public const string Section = "Capture";

    /// <summary>More text to scrub from captured pages, such as the name a site shows if it differs from your resume.</summary>
    public List<string> ExtraTerms { get; set; } = [];
    /// <summary>How long a page gets to fill in after it loads, before it is saved.</summary>
    public TimeSpan SettleTime { get; set; } = TimeSpan.FromSeconds(5);
}
