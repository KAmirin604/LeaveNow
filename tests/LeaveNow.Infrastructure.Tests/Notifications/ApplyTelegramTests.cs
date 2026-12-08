using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Screening;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Tailoring;
using LeaveNow.Infrastructure.Applying;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Sites;
using LeaveNow.Infrastructure.Tailoring;
using LeaveNow.Infrastructure.Tests.Discovery;
using LeaveNow.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Notifications;

public sealed class ApplyTelegramTests : IDisposable
{
    private const long OwnChat = 4242;
    private const long Stranger = 666;

    private readonly TestDb _db = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 4, 3, 0, 0, TimeSpan.Zero));
    private readonly FakeTelegramClient _telegram = new();
    private readonly RecordingJobClient _jobs = new();
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), $"leavenow-apply-telegram-{Guid.NewGuid():N}");
    private int _updateId;

    public void Dispose()
    {
        _db.Dispose();
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }

    private TelegramNotifier Notifier => new(MsOptions.Create(new TelegramOptions { BotToken = "1:test", ChatId = OwnChat }), _telegram);

    private async Task<JobPosting> AddJobAsync(JobStatus status, ApplyType applyType = ApplyType.InSite, int? resumeMessageId = null)
    {
        await using var db = _db.Create();
        var job = new JobPosting { ExternalId = Guid.NewGuid().ToString(), Title = "Backend Developer", Company = "Acme", Url = "https://www.linkedin.com/jobs/view/42", ApplyType = applyType };
        job.ApplyScreening(ScreeningResult.Pass);
        job.ApplyScoring(new ScoringDecision(JobStatus.BelowThreshold, 60));
        job.MoveTo(JobStatus.Approved);
        job.MoveTo(JobStatus.Tailored);
        if (status is JobStatus.Failed or JobStatus.Applied)
        {
            job.MoveTo(JobStatus.Applying);
        }

        if (status == JobStatus.Failed)
        {
            job.Fail("The Submit button is missing.");
        }
        else if (status is not (JobStatus.Tailored or JobStatus.Applying))
        {
            job.MoveTo(status);
        }

        db.Jobs.Add(job);
        await db.SaveChangesAsync();

        var pdf = Path.Combine(_dataDirectory, $"{job.Id}.pdf");
        Directory.CreateDirectory(_dataDirectory);
        await File.WriteAllBytesAsync(pdf, [0x25, 0x50, 0x44, 0x46]);
        db.TailoredResumes.Add(new TailoredResume
        {
            JobPostingId = job.Id, Content = new TailoredContent("", [], [], [], [], []), PdfPath = pdf, Verified = true, CreatedAt = _clock.Now, SentAt = _clock.Now,
            TelegramMessageId = resumeMessageId,
        });
        await db.SaveChangesAsync();
        return job;
    }

    private async Task<ApplicationAttempt> AddAttemptAsync(
        int jobId, ApplyOutcome outcome, string? error = null, bool screenshot = true, int screenshotHeight = 783)
    {
        await using var db = _db.Create();
        var attempt = ApplicationAttempt.Start(jobId, dryRun: outcome == ApplyOutcome.DryRun, _clock.Now);
        attempt.Finish(outcome, _clock.Now, error);
        db.ApplicationAttempts.Add(attempt);
        await db.SaveChangesAsync();
        if (screenshot)
        {
            attempt.ScreenshotPath = Path.Combine(_dataDirectory, $"{jobId}-{attempt.Id}.png");
            await File.WriteAllBytesAsync(attempt.ScreenshotPath, TelegramPhotoTests.PngOfSize(1398, screenshotHeight));
            await db.SaveChangesAsync();
        }

        return attempt;
    }

    private async Task<PendingQuestion> AskAsync(int jobId, FieldKind kind, params string[] options)
    {
        await using var db = _db.Create();
        var field = new FormField { Id = "q", Label = kind == FieldKind.Text ? "Why do you want this job?" : "How did you hear about this job?", Kind = kind, Required = true, Options = options };
        var question = PendingQuestion.Ask(jobId, field, _clock.Now);
        db.PendingQuestions.Add(question);
        await db.SaveChangesAsync();
        return question;
    }

    private async Task FlushAsync()
    {
        await using var db = _db.Create();
        await new TelegramJobs(db, Notifier, new RecordingDelay(), _clock, NullLogger<TelegramJobs>.Instance).FlushAsync(CancellationToken.None);
    }

    private async Task HandleAsync(Update update)
    {
        await using var db = _db.Create();
        var options = MsOptions.Create(new TelegramOptions { BotToken = "1:test", ChatId = OwnChat });
        await new TelegramUpdateHandler(db, _telegram, Notifier, _jobs, new RecordingDelay(), _clock, options, MsOptions.Create(new DiscoveryOptions()))
            .HandleAsync(update, CancellationToken.None);
    }

    private Update Tap(string data, int messageId = 77) => new()
    {
        Id = ++_updateId,
        CallbackQuery = new CallbackQuery
        {
            Id = $"tap-{_updateId}",
            Data = data,
            From = new User { Id = OwnChat, FirstName = "Me" },
            Message = new Message { Id = messageId, Chat = new Chat { Id = OwnChat } },
        },
    };

    private Update Reply(string text, int replyTo, long chat = OwnChat) => new()
    {
        Id = ++_updateId,
        Message = new Message
        {
            Id = 1000 + _updateId,
            Chat = new Chat { Id = chat },
            Text = text,
            ReplyToMessage = new Message { Id = replyTo, Chat = new Chat { Id = chat } },
        },
    };

    private async Task<(PendingQuestion Question, List<AnswerBankEntry> Bank)> QuestionAndBankAsync(int questionId)
    {
        await using var db = _db.Create();
        return (await db.PendingQuestions.AsNoTracking().SingleAsync(q => q.Id == questionId), await db.AnswerBank.AsNoTracking().ToListAsync());
    }

    private static string[] ButtonData(object? markup) =>
        markup is InlineKeyboardMarkup keyboard ? keyboard.InlineKeyboard.SelectMany(row => row).Select(b => b.CallbackData!).ToArray() : [];

    private async Task<JobStatus> StatusAsync(int jobId)
    {
        await using var db = _db.Create();
        return (await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId)).Status;
    }

    [Fact]
    public async Task A_choice_question_has_one_button_per_option_and_a_tap_answers_it_once()
    {
        var job = await AddJobAsync(JobStatus.Tailored);
        var question = await AskAsync(job.Id, FieldKind.Select, "LinkedIn", "A friend", "Company website");

        await FlushAsync();
        await FlushAsync();

        var sent = Assert.Single(_telegram.Sent);
        Assert.Contains("How did you hear about this job?", sent.Text);
        Assert.Equal([$"ans:{question.Id}:0", $"ans:{question.Id}:1", $"ans:{question.Id}:2", $"drop:{job.Id}"], ButtonData(sent.ReplyMarkup));
        var messageId = (await QuestionAndBankAsync(question.Id)).Question.TelegramMessageId!.Value;

        await HandleAsync(Tap($"ans:{question.Id}:1", messageId));

        var (answered, bank) = await QuestionAndBankAsync(question.Id);
        Assert.Equal("A friend", answered.Answer);
        var entry = Assert.Single(bank);
        Assert.Equal(("How did you hear about this job?", "A friend", AnswerSource.Telegram), (entry.Question, entry.Answer, entry.Source));
        Assert.Equal("Saved: A friend", _telegram.Answers[^1].Text);
        var edit = Assert.Single(_telegram.Edits);
        Assert.Equal(messageId, edit.MessageId);
        Assert.Contains("<b>Answered:</b> A friend", edit.Text);
        Assert.Null(edit.ReplyMarkup);
        Assert.Contains(_jobs.Created, created => created.Type == typeof(ApplyJobs));

        await HandleAsync(Tap($"ans:{question.Id}:0", messageId));

        Assert.Equal("A friend", Assert.Single((await QuestionAndBankAsync(question.Id)).Bank).Answer);
        Assert.Equal("Already answered: A friend", _telegram.Answers[^1].Text);
    }

    [Fact]
    public async Task An_unanswered_question_is_resent_at_the_bottom_after_three_hours_and_a_reply_to_the_new_copy_answers_it()
    {
        var job = await AddJobAsync(JobStatus.Tailored);
        var finished = await AddJobAsync(JobStatus.Applied);
        var question = await AskAsync(job.Id, FieldKind.Text);
        await AskAsync(finished.Id, FieldKind.Text);
        await FlushAsync();
        var first = (await QuestionAndBankAsync(question.Id)).Question.TelegramMessageId!.Value;

        _clock.Advance(TelegramJobs.QuestionReminderAfter - TimeSpan.FromMinutes(1));
        await FlushAsync();
        Assert.Single(_telegram.Sent);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await FlushAsync();
        await FlushAsync();

        Assert.Equal("Still waiting on 1 question. Re-sent below: reply to each one.", _telegram.Sent[1].Text);
        Assert.Contains("Why do you want this job?", _telegram.Sent[2].Text);
        Assert.Equal(3, _telegram.Sent.Count);
        var second = (await QuestionAndBankAsync(question.Id)).Question.TelegramMessageId!.Value;
        Assert.NotEqual(first, second);

        await HandleAsync(Reply("I build APIs every day", first));
        Assert.True((await QuestionAndBankAsync(question.Id)).Question.IsOpen);
        await HandleAsync(Reply("I build APIs every day", second));
        Assert.Equal("I build APIs every day", (await QuestionAndBankAsync(question.Id)).Question.Answer);
    }

    [Fact]
    public async Task The_questions_command_resends_every_waiting_question_now()
    {
        await HandleAsync(Command("/questions"));
        Assert.Equal("No form questions are waiting for your answer.", _telegram.Sent[^1].Text);

        var job = await AddJobAsync(JobStatus.Tailored);
        var choice = await AskAsync(job.Id, FieldKind.Select, "LinkedIn", "A friend");
        await AskAsync(job.Id, FieldKind.Text);
        await FlushAsync();
        var before = _telegram.Sent.Count;

        await HandleAsync(Command("/questions"));
        await FlushAsync();

        var after = _telegram.Sent.Skip(before).ToList();
        Assert.Equal(3, after.Count);
        Assert.Equal("Still waiting on 2 questions. Re-sent below: reply to each one.", after[0].Text);
        Assert.Equal([$"ans:{choice.Id}:0", $"ans:{choice.Id}:1", $"drop:{job.Id}"], ButtonData(after[1].ReplyMarkup));
        Assert.Contains("Why do you want this job?", after[2].Text);
    }

    [Fact]
    public async Task The_manual_command_resends_each_apply_yourself_job_with_its_pdf_and_i_applied_button()
    {
        await HandleAsync(Command("/manual"));
        Assert.Equal("No jobs are waiting for you to apply yourself.", _telegram.Sent[^1].Text);

        var older = await AddJobAsync(JobStatus.NeedsManual, ApplyType.External);
        var newer = await AddJobAsync(JobStatus.NeedsManual, ApplyType.External);
        await AddJobAsync(JobStatus.Applied);
        await AddAttemptAsync(older.Id, ApplyOutcome.NeedsManual, screenshot: false);
        await AddAttemptAsync(newer.Id, ApplyOutcome.NeedsManual, screenshot: false);

        await HandleAsync(Command("/manual"));

        Assert.Equal([$"done:{newer.Id}", $"drop:{newer.Id}", $"done:{older.Id}", $"drop:{older.Id}"], _telegram.Documents.SelectMany(d => ButtonData(d.ReplyMarkup)));
        Assert.All(_telegram.Documents, d => Assert.StartsWith("<b>Apply yourself: Backend Developer</b>", d.Caption));
        Assert.Contains("Ready with a resume: 2 above. Tap I applied on each one you finish.", _telegram.Sent[^1].Text);
        Assert.Contains("Waiting for GO: none.", _telegram.Sent[^1].Text);
    }

    private Update Command(string text) => new()
    {
        Id = ++_updateId,
        Message = new Message { Id = 2000 + _updateId, Chat = new Chat { Id = OwnChat }, Text = text },
    };

    [Fact]
    public async Task A_text_reply_to_the_question_answers_it_and_other_replies_do_nothing()
    {
        var job = await AddJobAsync(JobStatus.Tailored);
        var question = await AskAsync(job.Id, FieldKind.Text);
        await FlushAsync();
        var messageId = (await QuestionAndBankAsync(question.Id)).Question.TelegramMessageId!.Value;
        Assert.Equal([$"drop:{job.Id}"], ButtonData(_telegram.Sent[0].ReplyMarkup));

        await HandleAsync(Reply("Because I like it", messageId + 50));
        await HandleAsync(Reply("Because I like it", messageId, Stranger));
        Assert.True((await QuestionAndBankAsync(question.Id)).Question.IsOpen);

        await HandleAsync(Reply("  I build APIs every day  ", messageId));

        var (answered, bank) = await QuestionAndBankAsync(question.Id);
        Assert.Equal("I build APIs every day", answered.Answer);
        Assert.Equal(("I build APIs every day", AnswerSource.Telegram), (Assert.Single(bank).Answer, bank[0].Source));
        Assert.Contains("<b>Answered:</b> I build APIs every day", Assert.Single(_telegram.Edits).Text);
    }

    [Fact]
    public async Task A_multi_select_question_lists_its_options_and_a_reply_naming_several_answers_it()
    {
        var job = await AddJobAsync(JobStatus.Tailored);
        var question = await AskAsync(job.Id, FieldKind.MultiSelect, "MySQL", "PostgreSQL", "Oracle");
        await FlushAsync();
        var sent = Assert.Single(_telegram.Sent);
        Assert.Equal([$"drop:{job.Id}"], ButtonData(sent.ReplyMarkup));
        Assert.Contains("- PostgreSQL", sent.Text);
        var messageId = (await QuestionAndBankAsync(question.Id)).Question.TelegramMessageId!.Value;

        await HandleAsync(Reply("Oracle\nSQLite", messageId));
        Assert.True((await QuestionAndBankAsync(question.Id)).Question.IsOpen);
        Assert.Contains("Each line must be one of the options", _telegram.Sent[^1].Text);

        await HandleAsync(Reply("oracle\nMySQL", messageId));

        var (answered, bank) = await QuestionAndBankAsync(question.Id);
        Assert.Equal("MySQL; Oracle", answered.Answer);
        Assert.Equal("MySQL; Oracle", Assert.Single(bank).Answer);
    }

    [Fact]
    public async Task Retry_on_a_failed_application_queues_it_again_and_i_applied_marks_it_applied_once()
    {
        var failed = await AddJobAsync(JobStatus.Failed);
        var manual = await AddJobAsync(JobStatus.NeedsManual, ApplyType.External);

        await HandleAsync(Tap($"retry:{failed.Id}"));
        await HandleAsync(Tap($"retry:{failed.Id}"));
        await HandleAsync(Tap($"done:{manual.Id}"));
        await HandleAsync(Tap($"done:{manual.Id}"));

        Assert.Equal(JobStatus.Tailored, await StatusAsync(failed.Id));
        Assert.Equal(JobStatus.Applied, await StatusAsync(manual.Id));
        Assert.Equal(
            ["Queued to apply again", "Already answered. Queued to apply again", "Applied", "Already answered. Applied"],
            _telegram.Answers.Select(a => a.Text));
        Assert.Single(_jobs.Created, created => created.Type == typeof(ApplyJobs));
    }

    [Fact]
    public async Task Results_carry_their_screenshot_and_apply_yourself_carries_the_link_and_the_pdf()
    {
        var applied = await AddJobAsync(JobStatus.Applied);
        var failed = await AddJobAsync(JobStatus.Failed);
        var manual = await AddJobAsync(JobStatus.NeedsManual, ApplyType.External);
        await AddAttemptAsync(applied.Id, ApplyOutcome.Applied);
        await AddAttemptAsync(failed.Id, ApplyOutcome.Failed, "The Submit button is missing.");
        await AddAttemptAsync(manual.Id, ApplyOutcome.NeedsManual, screenshot: false);
        await AddAttemptAsync(manual.Id, ApplyOutcome.NeedsAnswer, screenshot: false);

        await FlushAsync();
        await FlushAsync();

        Assert.Equal(2, _telegram.Photos.Count);
        Assert.StartsWith("<b>Applied: Backend Developer</b>", _telegram.Photos[0].Caption);
        Assert.Empty(ButtonData(_telegram.Photos[0].ReplyMarkup));
        Assert.Contains("Reason: The Submit button is missing.", _telegram.Photos[1].Caption);
        Assert.Equal([$"retry:{failed.Id}", $"done:{failed.Id}", $"drop:{failed.Id}"], ButtonData(_telegram.Photos[1].ReplyMarkup));
        var document = Assert.Single(_telegram.Documents);
        Assert.StartsWith("<b>Apply yourself: Backend Developer</b>", document.Caption);
        Assert.Contains("href=\"https://www.linkedin.com/jobs/view/42\"", document.Caption);
        Assert.Equal([$"done:{manual.Id}", $"drop:{manual.Id}"], ButtonData(document.ReplyMarkup));
        Assert.Empty(_telegram.Sent);
    }

    [Fact]
    public async Task Drop_takes_a_failed_apply_yourself_or_question_job_out_of_the_queue_and_removes_the_buttons()
    {
        var failed = await AddJobAsync(JobStatus.Failed);
        var manual = await AddJobAsync(JobStatus.NeedsManual, ApplyType.External);
        var asking = await AddJobAsync(JobStatus.Tailored);
        await AskAsync(asking.Id, FieldKind.Text);
        var applied = await AddJobAsync(JobStatus.Applied);

        await HandleAsync(Tap($"drop:{failed.Id}", 601));
        await HandleAsync(Tap($"drop:{manual.Id}", 602));
        await HandleAsync(Tap($"drop:{asking.Id}", 603));
        await HandleAsync(Tap($"drop:{applied.Id}", 604));

        Assert.Equal(
            [JobStatus.Declined, JobStatus.Declined, JobStatus.Declined, JobStatus.Applied],
            [await StatusAsync(failed.Id), await StatusAsync(manual.Id), await StatusAsync(asking.Id), await StatusAsync(applied.Id)]);
        Assert.Equal(
            [TelegramUpdateHandler.Dropped, TelegramUpdateHandler.Dropped, TelegramUpdateHandler.Dropped, "Already answered. Applied"],
            _telegram.Answers.Select(a => a.Text));
        Assert.Equal([601, 602, 603, 604], _telegram.MarkupEdits.Select(edit => edit.MessageId));
        Assert.All(_telegram.MarkupEdits, edit => Assert.Null(edit.ReplyMarkup));
        Assert.DoesNotContain(_jobs.Created, created => created.Type == typeof(ApplyJobs));

        await FlushAsync();
        Assert.Empty(_telegram.Sent);
    }

    [Fact]
    public async Task I_applied_on_a_failed_application_marks_it_applied()
    {
        var failed = await AddJobAsync(JobStatus.Failed);
        await AddAttemptAsync(failed.Id, ApplyOutcome.Failed, "No Easy Apply button.");

        await HandleAsync(Tap($"done:{failed.Id}", 605));

        Assert.Equal(JobStatus.Applied, await StatusAsync(failed.Id));
        Assert.Equal("Applied", _telegram.Answers[^1].Text);
    }

    [Fact]
    public async Task A_finished_job_puts_its_outcome_on_its_resume_message_and_takes_the_cancel_button_away()
    {
        var applied = await AddJobAsync(JobStatus.Applied, resumeMessageId: 501);
        var manual = await AddJobAsync(JobStatus.NeedsManual, ApplyType.External, resumeMessageId: 502);
        var older = await AddJobAsync(JobStatus.Applied);
        var dryRun = await AddJobAsync(JobStatus.Tailored, resumeMessageId: 504);
        await AddAttemptAsync(applied.Id, ApplyOutcome.Applied);
        await AddAttemptAsync(manual.Id, ApplyOutcome.NeedsManual, screenshot: false);
        await AddAttemptAsync(older.Id, ApplyOutcome.Applied);
        await AddAttemptAsync(dryRun.Id, ApplyOutcome.DryRun);

        await FlushAsync();
        await FlushAsync();

        Assert.Equal([501, 502], _telegram.CaptionEdits.Select(edit => edit.MessageId));
        Assert.StartsWith("<b>Applied</b>\n\n<b>Resume for Backend Developer</b>", _telegram.CaptionEdits[0].Caption);
        Assert.StartsWith("<b>Apply yourself: see the message below</b>", _telegram.CaptionEdits[1].Caption);
        Assert.All(_telegram.CaptionEdits, edit => Assert.Null(edit.ReplyMarkup));
        Assert.All(_telegram.CaptionEdits, edit => Assert.DoesNotContain("Cancel", edit.Caption));
    }

    [Fact]
    public async Task A_resume_message_keeps_its_telegram_id()
    {
        var job = await AddJobAsync(JobStatus.Tailored);
        await using (var db = _db.Create())
        {
            var resume = await db.TailoredResumes.SingleAsync(r => r.JobPostingId == job.Id);
            resume.SentAt = null;
            await db.SaveChangesAsync();
        }

        await FlushAsync();

        await using var check = _db.Create();
        var sent = Assert.Single(_telegram.Documents);
        Assert.NotNull((await check.TailoredResumes.SingleAsync(r => r.JobPostingId == job.Id)).TelegramMessageId);
        Assert.Equal([$"cancel:{job.Id}"], ButtonData(sent.ReplyMarkup));
    }

    [Fact]
    public async Task A_screenshot_too_tall_for_a_telegram_photo_goes_as_a_file_and_the_messages_after_it_still_go()
    {
        var tall = await AddJobAsync(JobStatus.Applied);
        var next = await AddJobAsync(JobStatus.Applied);
        await AddAttemptAsync(tall.Id, ApplyOutcome.Applied, screenshotHeight: 10_667);
        await AddAttemptAsync(next.Id, ApplyOutcome.Applied);

        await FlushAsync();

        Assert.StartsWith("<b>Applied: Backend Developer</b>", Assert.Single(_telegram.Documents).Caption);
        Assert.StartsWith("<b>Applied: Backend Developer</b>", Assert.Single(_telegram.Photos).Caption);
    }

    [Fact]
    public async Task The_cap_notice_is_sent_once_per_day_and_again_when_a_raised_cap_is_reached()
    {
        await using (var db = _db.Create())
        {
            db.Profiles.Add(new UserProfile());
            await db.SaveChangesAsync();
        }

        var job = await AddJobAsync(JobStatus.Tailored);
        await AddFailedAttemptsAsync(job.Id, 10);
        _clock.Advance(TimeSpan.FromMinutes(30));
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture { ApplyForm = [] });

        await TickAtCapAsync(site, 10);
        await TickAtCapAsync(site, 10);
        await AddFailedAttemptsAsync(job.Id, 15);
        _clock.Advance(TimeSpan.FromMinutes(30));
        await TickAtCapAsync(site, 25);
        await TickAtCapAsync(site, 25);

        Assert.Empty(site.FormsOpened);
        Assert.Equal(
            ["Today's cap of 10 applications is reached.", "Today's cap of 25 applications is reached."],
            _telegram.Sent.Select(sent => sent.Text[..sent.Text.IndexOf(" is reached.", StringComparison.Ordinal)] + " is reached."));
    }

    private async Task AddFailedAttemptsAsync(int jobId, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await AddAttemptAsync(jobId, ApplyOutcome.Failed, screenshot: false);
        }

        await using var db = _db.Create();
        await db.ApplicationAttempts.ExecuteUpdateAsync(set => set.SetProperty(a => a.NotifiedAt, _clock.Now));
        (await db.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn)).DryRunOnly = false;
        await db.SaveChangesAsync();
    }

    private async Task TickAtCapAsync(FixtureJobSite site, int cap)
    {
        await using (var db = _db.Create())
        {
            await new ApplyJobs(
                    db, [site], new FakeBrowserSession(), Notifier, _jobs, new FixedRandom(0), _clock,
                    MsOptions.Create(new PipelineOptions { DailyApplyCap = cap }), MsOptions.Create(new DiscoveryOptions()),
                    MsOptions.Create(new StorageOptions { DataDirectory = _dataDirectory }), NullLogger<ApplyJobs>.Instance)
                .TickAsync(CancellationToken.None);
        }

        await FlushAsync();
    }
}
