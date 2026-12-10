using LeaveNow.Core.Notifications;
using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace LeaveNow.Infrastructure.Notifications;

public sealed class TelegramNotifier(IOptions<TelegramOptions> options, ITelegramBotClient? bot = null) : INotifier
{
    public static readonly LinkPreviewOptions NoPreview = new() { IsDisabled = true };

    public bool IsConfigured => bot is not null && options.Value.ChatId != 0;

    private ITelegramBotClient Bot => bot ?? throw new InvalidOperationException("Telegram isn't set up: no bot token.");

    public Task SendJobAlertAsync(JobAlert alert, CancellationToken cancellationToken) =>
        Bot.SendMessage(
            options.Value.ChatId,
            alert.ToHtml(),
            ParseMode.Html,
            replyMarkup: Buttons(alert),
            linkPreviewOptions: NoPreview,
            cancellationToken: cancellationToken);

    public async Task<int> SendTailoredResumeAsync(TailoredResumeMessage message, byte[] pdf, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(pdf);
        var sent = await Bot.SendDocument(
            options.Value.ChatId,
            InputFile.FromStream(stream, message.FileName),
            message.ToCaption(),
            ParseMode.Html,
            replyMarkup: ResumeButtons(message),
            cancellationToken: cancellationToken);
        return sent.MessageId;
    }

    public async Task MarkResumeFinishedAsync(int messageId, TailoredResumeMessage message, string outcome, CancellationToken cancellationToken)
    {
        try
        {
            await Bot.EditMessageCaption(options.Value.ChatId, messageId, message.ToCaption(outcome), ParseMode.Html, cancellationToken: cancellationToken);
        }
        catch (ApiRequestException exception) when (exception.Message.Contains("message is not modified", StringComparison.OrdinalIgnoreCase))
        {
        }
    }

    public async Task SendCoverLetterAsync(TailoredResumeMessage message, byte[] pdf, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(pdf);
        await Bot.SendDocument(
            options.Value.ChatId,
            InputFile.FromStream(stream, message.CoverLetterFileName),
            message.CoverLetterCaption,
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
                replyMarkup: RowOf(message.Buttons),
                linkPreviewOptions: NoPreview,
                cancellationToken: cancellationToken);
            return;
        }

        using var stream = new MemoryStream(screenshot);
        var file = InputFile.FromStream(stream, $"Job {message.JobId}.png");
        if (TelegramPhoto.Fits(screenshot))
        {
            await Bot.SendPhoto(
                options.Value.ChatId, file, message.ToCaption(), ParseMode.Html, replyMarkup: RowOf(message.Buttons), cancellationToken: cancellationToken);
        }
        else
        {
            await Bot.SendDocument(
                options.Value.ChatId, file, message.ToCaption(), ParseMode.Html, replyMarkup: RowOf(message.Buttons), cancellationToken: cancellationToken);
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
            replyMarkup: RowOf(message.Buttons),
            cancellationToken: cancellationToken);
    }

    public Task SendNoticeAsync(string text, SolveCaptchaCallback? button, CancellationToken cancellationToken) =>
        Bot.SendMessage(
            options.Value.ChatId,
            text,
            replyMarkup: button is null ? null : new InlineKeyboardMarkup(InlineKeyboardButton.WithCallbackData(SolveCaptchaCallback.Label, button.ToString())),
            cancellationToken: cancellationToken);

    /// <summary>One row per option, then Drop on its own row.</summary>
    public static InlineKeyboardMarkup QuestionButtons(QuestionMessage message) => new(
        message.Buttons.Select(b => new[] { InlineKeyboardButton.WithCallbackData(b.Label, b.Data.ToString()) })
            .Append([ButtonFor(message.Drop)]));

    public static InlineKeyboardMarkup? ButtonOf(CallbackData? button) => RowOf(button is null ? [] : [button]);

    /// <summary>All the buttons on one row, or no keyboard when there are none.</summary>
    public static InlineKeyboardMarkup? RowOf(IReadOnlyList<CallbackData> buttons) =>
        buttons.Count == 0 ? null : new InlineKeyboardMarkup([buttons.Select(ButtonFor).ToArray()]);

    private static InlineKeyboardButton ButtonFor(CallbackData button) => InlineKeyboardButton.WithCallbackData(
        button.Choice == JobChoice.Applied ? "I applied" : button.Choice.ToString(), button.ToString());

    /// <summary>A company-site job says what GO really does there, so it never looks like LeaveNow will apply.</summary>
    public static InlineKeyboardMarkup Buttons(JobAlert alert) => new(
    [
        [
            InlineKeyboardButton.WithCallbackData(alert.AppliesYourself ? "Get resume" : "GO", new CallbackData(JobChoice.Go, alert.JobId).ToString()),
            InlineKeyboardButton.WithCallbackData(alert.AppliesYourself ? "Skip" : "NO GO", new CallbackData(JobChoice.NoGo, alert.JobId).ToString()),
            InlineKeyboardButton.WithCallbackData("Later", new CallbackData(JobChoice.Later, alert.JobId).ToString()),
        ],
    ]);

    public static InlineKeyboardMarkup? ResumeButtons(TailoredResumeMessage message) => ButtonOf(message.Button);
}
