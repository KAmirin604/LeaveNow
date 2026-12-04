using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace LeaveNow.Infrastructure.Notifications;

/// <summary>
/// Long-polls Telegram for taps and commands (design §6), outside Hangfire so an answer never waits for a worker.
/// Registered only when a bot token is set. When Telegram is unreachable it logs and tries again; alerts meanwhile wait
/// in the database.
/// </summary>
public sealed class TelegramBotService(ITelegramBotClient bot, IServiceScopeFactory scopes, ILogger<TelegramBotService> logger) : BackgroundService
{
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    private const int PollSeconds = 30;
    private static readonly UpdateType[] Wanted = [UpdateType.Message, UpdateType.CallbackQuery];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        int? offset = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            Update[] updates;
            try
            {
                updates = await bot.GetUpdates(offset, timeout: PollSeconds, allowedUpdates: Wanted, cancellationToken: stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Telegram polling failed; trying again in {Delay}", RetryDelay);
                await Task.Delay(RetryDelay, stoppingToken);
                continue;
            }

            foreach (var update in updates)
            {
                // Telegram drops every update below the next offset, so a failing update can't come back forever.
                offset = update.Id + 1;
                await HandleAsync(update, stoppingToken);
            }
        }
    }

    private async Task HandleAsync(Update update, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TelegramUpdateHandler>().HandleAsync(update, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Telegram update {UpdateId} failed", update.Id);
        }
    }
}
