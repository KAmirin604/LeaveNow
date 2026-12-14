using System.Globalization;
using System.Text;
using Hangfire;
using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Applying;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Infrastructure.Tailoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace LeaveNow.Infrastructure.Notifications;

public sealed class TelegramUpdateHandler(
    LeaveNowDbContext db,
    ITelegramBotClient bot,
    INotifier notifier,
    IBackgroundJobClient backgroundJobs,
    IDelay delay,
    TimeProvider clock,
    IOptions<TelegramOptions> telegramOptions,
    IOptions<DiscoveryOptions> discoveryOptions)
{
    public const int PendingLimit = 10;

    public const string Dropped = "Dropped: LeaveNow won't try this job again.";

    private const string Commands = """
        /status  jobs, scans and sites
        /pending  re-send jobs LeaveNow can apply to itself, waiting for GO
        /manual  re-send jobs you apply to yourself, with their resumes
        /questions  re-send form questions waiting for your answer
        /coverletter 123  send job 123's cover letter
        /enhance 123 note  change job 123's resume as the note says (or reply to the resume)
        /scan  scan now
        /pause  stop automatic scans
        /resume  start automatic scans again
        """;

    public async Task HandleAsync(Update update, CancellationToken cancellationToken)
    {
        if (ChatOf(update) is not { } chatId)
        {
            return;
        }

        var ownChat = telegramOptions.Value.ChatId;
        if (ownChat == 0)
        {
            if (CommandOf(update.Message) == "/start")
            {
                await ReplyAsync(chatId, SetupText(chatId), cancellationToken);
            }

            return;
        }

        if (chatId != ownChat)
        {
            return;
        }

        if (update.CallbackQuery is { } tap)
        {
            await HandleTapAsync(tap, cancellationToken);
        }
        else if (CommandOf(update.Message) is { } command)
        {
            if (await RunAsync(command, ArgumentOf(update.Message), cancellationToken) is { } reply)
            {
                await ReplyAsync(chatId, reply, cancellationToken);
            }
        }
        else if (update.Message is { ReplyToMessage: { } repliedTo, Text: { } text })
        {
            await HandleReplyAsync(chatId, repliedTo.Id, text, cancellationToken);
        }
    }

    private async Task HandleReplyAsync(long chatId, int repliedToId, string text, CancellationToken cancellationToken)
    {
        var question = await db.PendingQuestions.SingleOrDefaultAsync(q => q.TelegramMessageId == repliedToId, cancellationToken);
        if (question is null)
        {
            var resume = await db.TailoredResumes.AsNoTracking().FirstOrDefaultAsync(r => r.TelegramMessageId == repliedToId, cancellationToken);
            await ReplyAsync(
                chatId,
                resume is null
                    ? "Reply to a resume to change it, or to a question to answer it. /enhance 123 your note changes job 123's resume."
                    : await EnhanceAsync(resume.JobPostingId, text, cancellationToken),
                cancellationToken);
            return;
        }

        if (!question.IsOpen)
        {
            await ReplyAsync(chatId, $"That question is already answered: {question.Answer}", cancellationToken);
            return;
        }

        if (await QuestionAnswers.AnswerAsync(db, question, text, AnswerSource.Telegram, clock.GetUtcNow(), cancellationToken) is not { } answer)
        {
            await ReplyAsync(
                chatId,
                question.Kind == FieldKind.MultiSelect
                    ? $"Each line must be one of the options: {string.Join("; ", question.Options)}"
                    : $"That isn't one of the options. Tap one of: {string.Join(", ", question.Options)}",
                cancellationToken);
            return;
        }

        ApplyJobs.Enqueue(backgroundJobs);
        await EditQuestionAsync(chatId, question, answer, cancellationToken);
    }

    private async Task HandleAnswerTapAsync(CallbackQuery tap, AnswerCallback data, CancellationToken cancellationToken)
    {
        var question = await db.PendingQuestions.SingleOrDefaultAsync(q => q.Id == data.QuestionId, cancellationToken);
        if (question is null || data.OptionIndex >= question.Options.Count)
        {
            await bot.AnswerCallbackQuery(tap.Id, "That button no longer works.", cancellationToken: cancellationToken);
            return;
        }

        var answer = question.IsOpen
            ? await QuestionAnswers.AnswerAsync(db, question, question.Options[data.OptionIndex], AnswerSource.Telegram, clock.GetUtcNow(), cancellationToken)
            : null;
        if (answer is not null)
        {
            ApplyJobs.Enqueue(backgroundJobs);
        }

        await bot.AnswerCallbackQuery(
            tap.Id,
            answer is null ? $"Already answered: {question.Answer}" : $"Saved: {answer}",
            cancellationToken: cancellationToken);
        if (tap.Message is { } message)
        {
            await EditQuestionAsync(message.Chat.Id, question, question.Answer!, cancellationToken);
        }
    }

    private async Task EditQuestionAsync(long chatId, PendingQuestion question, string answer, CancellationToken cancellationToken)
    {
        if (question.TelegramMessageId is not { } messageId)
        {
            return;
        }

        var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == question.JobPostingId, cancellationToken);
        await IgnoreUnchangedAsync(bot.EditMessageText(
            chatId, messageId, ApplyMessages.Question(question, job).ToHtml(answer), ParseMode.Html, cancellationToken: cancellationToken));
    }

    private static long? ChatOf(Update update) =>
        update.Message?.Chat.Id ?? update.CallbackQuery?.Message?.Chat.Id ?? update.CallbackQuery?.From.Id;

    /// <summary>"/pending@leavenow_bot extra" reads as "/pending".</summary>
    private static string? CommandOf(Message? message)
    {
        var text = message?.Text?.Trim();
        if (text is null || !text.StartsWith('/'))
        {
            return null;
        }

        var word = text.Split(' ', 2)[0];
        return word.Split('@', 2)[0].ToLowerInvariant();
    }

    /// <summary>"/coverletter 123" gives "123".</summary>
    private static string ArgumentOf(Message? message) =>
        message?.Text?.Trim().Split(' ', 2, StringSplitOptions.TrimEntries) is [_, var argument] ? argument : "";

    private static string SetupText(long chatId) => $"""
        This chat's ID is {chatId}. Set it on the PC that runs LeaveNow:

        dotnet user-secrets set "Telegram:ChatId" "{chatId}" --project src/LeaveNow.Api

        Then restart LeaveNow and send /start again.
        """;

    private Task ReplyAsync(long chatId, string text, CancellationToken cancellationToken) =>
        bot.SendMessage(chatId, text, cancellationToken: cancellationToken);

    private async Task HandleTapAsync(CallbackQuery tap, CancellationToken cancellationToken)
    {
        if (AnswerCallback.Parse(tap.Data) is { } answer)
        {
            await HandleAnswerTapAsync(tap, answer, cancellationToken);
            return;
        }

        if (SolveCaptchaCallback.Parse(tap.Data) is { } solve)
        {
            await HandleSolveCaptchaTapAsync(tap, solve.Site, cancellationToken);
            return;
        }

        var data = CallbackData.Parse(tap.Data);
        var job = data is null ? null : await db.Jobs.SingleOrDefaultAsync(j => j.Id == data.JobId, cancellationToken);
        if (data is null || job is null)
        {
            await bot.AnswerCallbackQuery(tap.Id, "That button no longer works.", cancellationToken: cancellationToken);
            return;
        }

        var applyMessage = TappedOnApplyResultMessage(data.Choice, job.RetryTo);
        var next = JobDecision.Decide(job.Status, data.Choice, job.RetryTo);
        if (next is { } status && status != job.Status)
        {
            job.MoveTo(status);
            await db.SaveChangesAsync(cancellationToken);
            if (status == JobStatus.Approved)
            {
                TailoringJobs.Enqueue(backgroundJobs, job.Id);
            }
            else if (status == JobStatus.Tailored)
            {
                ApplyJobs.Enqueue(backgroundJobs);
            }
        }

        var outcome = JobDecision.Describe(job.Status);
        await bot.AnswerCallbackQuery(
            tap.Id,
            next is null ? $"Already answered. {outcome}" : data.Choice == JobChoice.Drop ? Dropped : outcome,
            cancellationToken: cancellationToken);
        if (tap.Message is not { } message)
        {
            return;
        }

        if (data.Choice == JobChoice.Drop)
        {
            // Drop sits on failed, apply-yourself and question messages alike: the text stays and only the buttons go.
            await IgnoreUnchangedAsync(bot.EditMessageReplyMarkup(message.Chat.Id, message.Id, replyMarkup: null, cancellationToken: cancellationToken));
        }
        else if (applyMessage)
        {
            var result = await ApplyMessages.LatestResultAsync(db, job, cancellationToken);
            var caption = result?.ToCaption(outcome) ?? MessageHtml.Escape(outcome);
            await IgnoreUnchangedAsync(message.Text is not null
                ? bot.EditMessageText(message.Chat.Id, message.Id, caption, ParseMode.Html, linkPreviewOptions: TelegramNotifier.NoPreview, cancellationToken: cancellationToken)
                : bot.EditMessageCaption(message.Chat.Id, message.Id, caption, ParseMode.Html, cancellationToken: cancellationToken));
        }
        else if (data.Choice is JobChoice.Cancel or JobChoice.Retry)
        {
            await EditResumeAsync(message, job, outcome, cancellationToken);
        }
        else
        {
            var alert = (await JobAlerts.LoadAsync(db, [job], cancellationToken))[job.Id];
            await IgnoreUnchangedAsync(bot.EditMessageText(
                message.Chat.Id,
                message.Id,
                alert.ToHtml(outcome),
                ParseMode.Html,
                linkPreviewOptions: TelegramNotifier.NoPreview,
                replyMarkup: job.Status == JobStatus.Notified ? TelegramNotifier.Buttons(alert) : null,
                cancellationToken: cancellationToken));
        }
    }

    /// <summary>The button goes either way: a later notice brings a fresh one if the CAPTCHA is still there.</summary>
    private async Task HandleSolveCaptchaTapAsync(CallbackQuery tap, JobSource site, CancellationToken cancellationToken)
    {
        var state = await db.SiteStates.AsNoTracking().SingleAsync(s => s.Site == site, cancellationToken);
        var name = JobSites.All[site].DisplayName;
        var waiting = CaptchaJobs.IsWaiting(state, clock.GetUtcNow());
        if (waiting)
        {
            CaptchaJobs.Enqueue(backgroundJobs, site);
        }

        await bot.AnswerCallbackQuery(
            tap.Id,
            waiting
                ? $"Opening {name} in the LeaveNow window on your PC. Solve the CAPTCHA there; LeaveNow notices when it's gone."
                : $"{name} isn't paused on a CAPTCHA any more.",
            showAlert: true,
            cancellationToken: cancellationToken);
        if (tap.Message is { } message)
        {
            await IgnoreUnchangedAsync(bot.EditMessageReplyMarkup(message.Chat.Id, message.Id, replyMarkup: null, cancellationToken: cancellationToken));
        }
    }

    private static bool TappedOnApplyResultMessage(JobChoice choice, JobStatus? retryTo) =>
        choice == JobChoice.Applied || (choice == JobChoice.Retry && retryTo == JobStatus.Tailored);

    /// <summary>The PDF stays; its caption shows the outcome and loses the button.</summary>
    private async Task EditResumeAsync(Message message, JobPosting job, string outcome, CancellationToken cancellationToken)
    {
        var resume = await db.TailoredResumes.AsNoTracking().SingleOrDefaultAsync(r => r.JobPostingId == job.Id, cancellationToken);
        var caption = resume is null
            ? MessageHtml.Escape(outcome)
            : (await TailoredResumeMessages.LoadAsync(db, job, resume, cancellationToken)).ToCaption(outcome);
        await IgnoreUnchangedAsync(bot.EditMessageCaption(message.Chat.Id, message.Id, caption, ParseMode.Html, cancellationToken: cancellationToken));
    }

    private static async Task IgnoreUnchangedAsync(Task edit)
    {
        try
        {
            await edit;
        }
        catch (ApiRequestException exception) when (exception.Message.Contains("message is not modified", StringComparison.OrdinalIgnoreCase))
        {
            // A repeated tap renders the same text, and Telegram refuses an edit that changes nothing.
        }
    }

    /// <returns>The reply, or null when the command already sent what was asked for.</returns>
    private async Task<string?> RunAsync(string command, string argument, CancellationToken cancellationToken) => command switch
    {
        "/start" => $"LeaveNow is connected. Good jobs arrive here as they're scored.\n\n{Commands}",
        "/status" => await StatusAsync(cancellationToken),
        "/pending" => await PendingAsync(cancellationToken),
        "/questions" => await ResendQuestionsAsync(cancellationToken),
        "/manual" => await ManualAsync(cancellationToken),
        "/coverletter" => await CoverLetterAsync(argument, cancellationToken),
        "/enhance" => await EnhanceCommandAsync(argument, cancellationToken),
        "/scan" => await ScanAsync(),
        "/pause" => await SetPausedAsync(true, cancellationToken),
        "/resume" => await SetPausedAsync(false, cancellationToken),
        _ => $"Commands:\n{Commands}",
    };

    /// <summary>"/enhance 123 put SAP first" changes job 123's resume.</summary>
    private async Task<string> EnhanceCommandAsync(string argument, CancellationToken cancellationToken)
    {
        var parts = argument.Split(' ', 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !int.TryParse(parts[0].TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out var jobId))
        {
            return "Which job, and what to change? Send /enhance with its number and your note, like /enhance 123 put the SAP work first. Or reply to the resume with your note.";
        }

        return parts.Length < 2
            ? $"What should change in job {jobId}'s resume? Send /enhance {jobId} and your note, like /enhance {jobId} put the SAP work first."
            : await EnhanceAsync(jobId, parts[1], cancellationToken);
    }

    private async Task<string> EnhanceAsync(int jobId, string note, CancellationToken cancellationToken)
    {
        if (await db.Jobs.AsNoTracking().SingleOrDefaultAsync(j => j.Id == jobId, cancellationToken) is not { } job)
        {
            return $"There's no job {jobId}.";
        }

        if (string.IsNullOrWhiteSpace(note))
        {
            return $"What should change in job {jobId}'s resume? Reply with your note.";
        }

        var resume = await db.TailoredResumes.AsNoTracking().SingleOrDefaultAsync(r => r.JobPostingId == jobId, cancellationToken);
        if (TailoringJobs.WhyNotEnhance(job, resume) is { } why)
        {
            return why;
        }

        TailoringJobs.EnqueueEnhance(backgroundJobs, jobId, note);
        return $"Changing job {jobId}'s resume as you asked. The new one arrives here in a minute or two. It still uses only facts from your profile.";
    }

    /// <summary>Every tailored resume comes with a cover letter, sent only when this asks for it.</summary>
    private async Task<string?> CoverLetterAsync(string argument, CancellationToken cancellationToken)
    {
        if (!int.TryParse(argument.TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out var jobId))
        {
            return "Which job? Send /coverletter with its number, like /coverletter 123.";
        }

        if (await db.Jobs.AsNoTracking().SingleOrDefaultAsync(j => j.Id == jobId, cancellationToken) is not { } job)
        {
            return $"There's no job {jobId}.";
        }

        var resume = await db.TailoredResumes.AsNoTracking().SingleOrDefaultAsync(r => r.JobPostingId == jobId, cancellationToken);
        if (resume is null)
        {
            return $"Job {jobId} has no tailored resume yet, and its cover letter is written with it. Tap GO or Get resume on the job first.";
        }

        if (resume.CoverLetterPdfPath is not { } path || !File.Exists(path))
        {
            return $"Job {jobId}'s resume was tailored without a cover letter. Tap Retry on it to tailor both again.";
        }

        var message = await TailoredResumeMessages.LoadAsync(db, job, resume, cancellationToken);
        await notifier.SendCoverLetterAsync(message, await File.ReadAllBytesAsync(path, cancellationToken), cancellationToken);
        return null;
    }

    private async Task<string> StatusAsync(CancellationToken cancellationToken)
    {
        var counts = await db.Jobs.GroupBy(j => j.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var schedule = await db.ScanSchedules.AsNoTracking().SingleAsync(cancellationToken);
        var sites = await db.SiteStates.AsNoTracking().ToListAsync(cancellationToken);
        var now = clock.GetUtcNow();

        var text = new StringBuilder("Jobs: ");
        text.AppendJoin(", ", counts.OrderBy(c => c.Status).Select(c => $"{c.Status} {c.Count}").DefaultIfEmpty("none yet"));
        text.Append("\nLast scan: ").Append(schedule.LastStartedAt is { } started && (schedule.LastFinishedAt is not { } finished || started > finished)
            ? "running now"
            : schedule.LastFinishedAt is { } last ? $"finished {Format(last)}" : "none yet");
        text.Append("\nNext scan: ").Append(
            schedule.Paused ? "automatic scans are paused (/resume)"
            : !discoveryOptions.Value.AutoScan ? "automatic scans are off"
            : schedule.NextScanAt is { } next ? $"after {Format(next)}"
            : "at the next check");
        foreach (var site in sites.OrderBy(s => s.Site))
        {
            text.Append('\n').Append(JobSites.All[site.Site].DisplayName).Append(": ");
            text.Append(site.IsPaused(now) ? $"paused ({site.PauseReason})" : "active");
        }

        return text.ToString();
    }

    private string Format(DateTimeOffset time) =>
        TimeZoneInfo.ConvertTime(time, clock.LocalTimeZone).ToString("d MMM HH:mm", CultureInfo.InvariantCulture);

    private async Task<string> ResendQuestionsAsync(CancellationToken cancellationToken)
    {
        var waiting = await TelegramJobs.WaitingQuestions(db).ToListAsync(cancellationToken);
        if (waiting.Count == 0)
        {
            return "No form questions are waiting for your answer.";
        }

        waiting.ForEach(question => question.Resend());
        await db.SaveChangesAsync(cancellationToken);
        TelegramJobs.Enqueue(backgroundJobs);
        return TelegramJobs.ResendText(waiting.Count);
    }

    /// <summary>Jobs you apply to yourself: the tailored ones with their PDF and I applied button, then the ones still waiting for GO.</summary>
    private async Task<string> ManualAsync(CancellationToken cancellationToken)
    {
        var ready = db.Jobs.Where(j => j.Status == JobStatus.NeedsManual);
        var readyTotal = await ready.CountAsync(cancellationToken);
        foreach (var job in await BestAsync(ready, cancellationToken))
        {
            var pdfPath = await db.TailoredResumes.Where(r => r.JobPostingId == job.Id).Select(r => r.PdfPath).SingleOrDefaultAsync(cancellationToken);
            if (await ApplyMessages.LatestResultAsync(db, job, cancellationToken) is not { } message || pdfPath is null || !File.Exists(pdfPath))
            {
                continue;
            }

            await delay.WaitAsync(TelegramJobs.SendGap, cancellationToken);
            await notifier.SendApplyYourselfAsync(message, await File.ReadAllBytesAsync(pdfPath, cancellationToken), cancellationToken);
        }

        var (undecidedSent, undecidedTotal) = await SendAlertsAsync(
            db.Jobs.Where(j => j.Status == JobStatus.Notified && j.ApplyType == ApplyType.External), cancellationToken);
        if (readyTotal == 0 && undecidedTotal == 0)
        {
            return "No jobs are waiting for you to apply yourself.";
        }

        return $"""
            Jobs you apply to yourself, on the company's site:
            Ready with a resume: {Shown(Math.Min(readyTotal, PendingLimit), readyTotal)}. Tap I applied on each one you finish.
            Waiting for GO: {Shown(undecidedSent, undecidedTotal)}. GO tailors a resume for you.
            """;
    }

    /// <summary>Jobs LeaveNow can apply to itself, waiting for GO or NO GO. Company-site jobs are in /manual.</summary>
    private async Task<string> PendingAsync(CancellationToken cancellationToken)
    {
        var (sent, total) = await SendAlertsAsync(
            db.Jobs.Where(j => j.Status == JobStatus.Notified && j.ApplyType != ApplyType.External), cancellationToken);
        return total == 0
            ? "No jobs LeaveNow can apply to itself are waiting for your answer. /manual has the ones you apply to yourself."
            : $"Jobs LeaveNow can apply to itself, waiting for your answer: {Shown(sent, total)}. /manual has the ones you apply to yourself.";
    }

    private async Task<(int Sent, int Total)> SendAlertsAsync(IQueryable<JobPosting> notified, CancellationToken cancellationToken)
    {
        var total = await notified.CountAsync(cancellationToken);
        var jobs = await BestAsync(notified, cancellationToken);
        var alerts = await JobAlerts.LoadAsync(db, jobs, cancellationToken);
        foreach (var job in jobs)
        {
            await delay.WaitAsync(TelegramJobs.SendGap, cancellationToken);
            await notifier.SendJobAlertAsync(alerts[job.Id], cancellationToken);
        }

        return (jobs.Count, total);
    }

    private static Task<List<JobPosting>> BestAsync(IQueryable<JobPosting> jobs, CancellationToken cancellationToken) => jobs
        .OrderByDescending(j => j.Score)
        .ThenByDescending(j => j.Id)
        .Take(PendingLimit)
        .ToListAsync(cancellationToken);

    private static string Shown(int sent, int total) => total == 0 ? "none" : sent < total ? $"best {sent} of {total} above" : $"{total} above";

    private Task<string> ScanAsync()
    {
        DiscoveryJobs.EnqueueScanNow(backgroundJobs);
        return Task.FromResult("Scan queued. Good new jobs arrive here once they're scored.");
    }

    private async Task<string> SetPausedAsync(bool paused, CancellationToken cancellationToken)
    {
        var schedule = await db.ScanSchedules.SingleAsync(cancellationToken);
        if (paused)
        {
            schedule.Pause();
        }
        else
        {
            schedule.Resume();
        }

        await db.SaveChangesAsync(cancellationToken);
        return paused
            ? "Automatic scans are paused. /scan still runs one, and /resume starts them again."
            : "Automatic scans are on again.";
    }
}
