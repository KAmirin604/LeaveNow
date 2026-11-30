namespace LeaveNow.Infrastructure.Options;

public class TelegramOptions
{
    public const string Section = "Telegram";

    /// <summary>Set with: dotnet user-secrets set "Telegram:BotToken" "..." --project src/LeaveNow.Api</summary>
    public string BotToken { get; set; } = "";
    /// <summary>Your own chat ID. The bot ignores messages from anyone else.</summary>
    public long ChatId { get; set; }
}
