using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.Options;
using Telegram.Bot;

namespace LeaveNow.Api.Endpoints;

public static class TelegramEndpoints
{
    public enum TelegramSetup
    {
        /// <summary>No bot token: nothing is sent and the bot doesn't listen.</summary>
        NotSetUp,
        /// <summary>A token but no chat ID: the bot answers /start with the chat's ID and nothing else.</summary>
        WaitingForStart,
        Connected,
    }

    /// <param name="BotName">The bot's @username, or null without a token or when Telegram didn't answer.</param>
    public sealed record TelegramStatus(TelegramSetup Setup, string? BotName);

    /// <summary>Settings polls this, so an unreachable Telegram must not hold the page up.</summary>
    private static readonly TimeSpan BotNameTimeout = TimeSpan.FromSeconds(5);

    public static RouteGroupBuilder MapTelegramEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/telegram", Get);
        return api;
    }

    private static async Task<IResult> Get(IServiceProvider services, IOptions<TelegramOptions> options, CancellationToken cancellationToken)
    {
        // The client is registered only when a bot token is set.
        if (services.GetService<ITelegramBotClient>() is not { } bot)
        {
            return Results.Ok(new TelegramStatus(TelegramSetup.NotSetUp, null));
        }

        var setup = options.Value.ChatId == 0 ? TelegramSetup.WaitingForStart : TelegramSetup.Connected;
        return Results.Ok(new TelegramStatus(setup, await BotNameAsync(bot, cancellationToken)));
    }

    private static async Task<string?> BotNameAsync(ITelegramBotClient bot, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(BotNameTimeout);
        try
        {
            return (await bot.GetMe(timeout.Token)).Username;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }
}
