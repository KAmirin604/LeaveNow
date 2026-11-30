namespace LeaveNow.Infrastructure.Options;

public class ClaudeOptions
{
    public const string Section = "Claude";

    /// <summary>Set with: dotnet user-secrets set "Claude:ApiKey" "..." --project src/LeaveNow.Api</summary>
    public string ApiKey { get; set; } = "";
    public string ScreeningModel { get; set; } = "claude-haiku-5-5";
    public string WritingModel { get; set; } = "claude-sonnet-5-5";
}
