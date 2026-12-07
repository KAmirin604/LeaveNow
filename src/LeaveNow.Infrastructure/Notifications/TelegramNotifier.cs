using LeaveNow.Core.Notifications;
using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace LeaveNow.Infrastructure.Notifications;

/// <summary>
/// Sends to the user's own chat. <paramref name="bot"/> is registered only when a bot token is set (decision 4 of
/// milestone 4), so without one this notifier reports that it isn't configured and nothing is sent.
/// </summary>
public sealed class TelegramNotifier(IOptions<TelegramOptions> options, ITelegramBotClient? bot = null) : INotifier
{
    /// <summary>A listing preview would push the buttons below the fold on a phone.</summary>
    public static readonly LinkPreviewOptions NoPreview = new() { IsDisabled = true };

    public bool IsConfigured => bot is not null && options.Value.ChatId != 0;

    private ITelegramBotClient Bot => bot ?? throw new InvalidOperationException("Telegram isn't set up: no bot token.");

    public Task SendJobAlertAsync(JobAlert alert, CancellationToken cancellationToken) =>
        Bot.SendMessage(
            options.Value.ChatId,
            alert.ToHtml(),
            ParseMode.Html,
            replyMarkup: Buttons(alert.JobId),
            linkPreviewOptions: NoPreview,
            cancellationToken: cancellationToken);

    public async Task SendTailoredResumeAsync(TailoredResumeMessage message, byte[] pdf, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(pdf);
        await Bot.SendDocument(
            options.Value.ChatId,
            InputFile.FromStream(stream, message.FileName),
            message.ToCaption(),
            ParseMode.Html,
            replyMarkup: ResumeButtons(message),
            cancellationToken: cancellationToken);
    }

    public async Task<int> SendQuestionAsync(QuestionMessage message, CancellationToken cancellationToken)
    {
        var sent = await Bot.SendMessage(
            options.Value.ChatId,
            message.ToHtml(),
            ParseMode.Html,
            replyMarkup: QuestionButtons(message),
            cancellationToken: cancellationToken);
        return sent.Id;
    }

    public async Task SendApplyResultAsync(ApplyResultMessage message, byte[]? screenshot, CancellationToken cancellationToken)
    {
        if (screenshot is null)
        {
            await Bot.SendMessage(
                options.Value.ChatId,
                message.ToCaption(),
                ParseMode.Html,
                replyMarkup: ButtonOf(message.Button),
                linkPreviewOptions: NoPreview,
                cancellationToken: cancellationToken);
            return;
        }

        using var stream = new MemoryStream(screenshot);
        var file = InputFile.FromStream(stream, $"Job {message.JobId}.png");
        if (TelegramPhoto.Fits(screenshot))
        {
            await Bot.SendPhoto(
                options.Value.ChatId, file, message.ToCaption(), ParseMode.Html, replyMarkup: ButtonOf(message.Button), cancellationToken: cancellationToken);
        }
        else
        {
            await Bot.SendDocument(
                options.Value.ChatId, file, message.ToCaption(), ParseMode.Html, replyMarkup: ButtonOf(message.Button), cancellationToken: cancellationToken);
        }
    }

    public async Task SendApplyYourselfAsync(ApplyResultMessage message, byte[] pdf, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(pdf);
        await Bot.SendDocument(
            options.Value.ChatId,
            InputFile.FromStream(stream, message.FileName),
            message.ToCaption(),
            ParseMode.Html,
            replyMarkup: ButtonOf(message.Button),
            cancellationToken: cancellationToken);
    }

    public Task SendNoticeAsync(string text, CancellationToken cancellationToken) =>
        Bot.SendMessage(options.Value.ChatId, text, cancellationToken: cancellationToken);

    /// <summary>One button per option, one per row so long options stay readable.</summary>
    public static InlineKeyboardMarkup? QuestionButtons(QuestionMessage message) => message.Buttons.Count > 0
        ? new InlineKeyboardMarkup(message.Buttons.Select(b => new[] { InlineKeyboardButton.WithCallbackData(b.Label, b.Data.ToString()) }))
        : null;

    public static InlineKeyboardMarkup? ButtonOf(CallbackData? button) => button is null
        ? null
        : new InlineKeyboardMarkup([[InlineKeyboardButton.WithCallbackData(button.Choice == JobChoice.Applied ? "I applied" : button.Choice.ToString(), button.ToString())]]);

    public static InlineKeyboardMarkup Buttons(int jobId) => new(
    [
        [
            InlineKeyboardButton.WithCallbackData("GO", new CallbackData(JobChoice.Go, jobId).ToString()),
            InlineKeyboardButton.WithCallbackData("NO GO", new CallbackData(JobChoice.NoGo, jobId).ToString()),
            InlineKeyboardButton.WithCallbackData("Later", new CallbackData(JobChoice.Later, jobId).ToString()),
        ],
    ]);

    /// <summary>Cancel or Retry while the job waits for it; no buttons once it has moved on.</summary>
    public static InlineKeyboardMarkup? ResumeButtons(TailoredResumeMessage message) => ButtonOf(message.Button);
}
