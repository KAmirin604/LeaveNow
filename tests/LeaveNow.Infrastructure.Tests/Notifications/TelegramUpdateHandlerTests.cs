using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Scoring;
using LeaveNow.Core.Tailoring;
using LeaveNow.Infrastructure.Sites;
using LeaveNow.Infrastructure.Tailoring;
using LeaveNow.Infrastructure.Tests.Discovery;
using LeaveNow.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Notifications;

public sealed class TelegramUpdateHandlerTests : IDisposable
{
    private const long OwnChat = 4242;
    private const long Stranger = 666;

    private readonly TestDb _db = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeTelegramClient _telegram = new();
    private readonly RecordingJobClient _jobs = new();
    private int _updateId;

    public void Dispose() => _db.Dispose();

    private async Task<int> AddJobAsync(JobStatus status, int score = 80, string title = "Backend Developer", ApplyType applyType = ApplyType.Unknown)
    {
        await using var db = _db.Create();
        var job = new JobPosting { ExternalId = $"{title}-{score}", Title = title, Company = "Acme", Url = $"https://www.linkedin.com/jobs/view/{score}", ApplyType = applyType };
        job.MoveTo(JobStatus.Screened);
        job.ApplyScoring(new ScoringDecision(JobStatus.Scored, score));
        if (status is JobStatus.Notified or JobStatus.Approved or JobStatus.Declined)
        {
            job.MoveTo(JobStatus.Notified);
        }

        if (status is JobStatus.Approved or JobStatus.Declined)
        {
            job.MoveTo(status);
        }

        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        db.JobScores.Add(JobScore.Full(job.Id, new FullScore(new ScoreBreakdown(score, score, score, score), ["C#"], ["Go"], "test-model"), _clock.Now));
        await db.SaveChangesAsync();
        return job.Id;
    }

    private async Task HandleAsync(Update update, long ownChat = OwnChat)
    {
        await using var db = _db.Create();
        var telegramOptions = MsOptions.Create(new TelegramOptions { BotToken = "1:test", ChatId = ownChat });
        var handler = new TelegramUpdateHandler(
            db,
            _telegram,
            new TelegramNotifier(telegramOptions, _telegram),
            _jobs,
            new RecordingDelay(),
            _clock,
            telegramOptions,
            MsOptions.Create(new DiscoveryOptions()));
        await handler.HandleAsync(update, CancellationToken.None);
    }

    private Update Command(string text, long chat = OwnChat) => new()
    {
        Id = ++_updateId,
        Message = new Message { Id = _updateId, Chat = new Chat { Id = chat }, Text = text },
    };

    private Update Tap(string data, long chat = OwnChat, int messageId = 77) => new()
    {
        Id = ++_updateId,
        CallbackQuery = new CallbackQuery
        {
            Id = $"tap-{_updateId}",
            Data = data,
            From = new User { Id = chat, FirstName = "Me" },
            Message = new Message { Id = messageId, Chat = new Chat { Id = chat } },
        },
    };

    private async Task<JobStatus> StatusAsync(int jobId)
    {
        await using var db = _db.Create();
        return (await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId)).Status;
    }

    [Fact]
    public async Task Go_approves_a_notified_job_answers_the_tap_and_edits_the_message()
    {
        var jobId = await AddJobAsync(JobStatus.Notified);

        await HandleAsync(Tap($"go:{jobId}"));

        Assert.Equal(JobStatus.Approved, await StatusAsync(jobId));
        Assert.Equal("Approved: tailoring your resume now", Assert.Single(_telegram.Answers).Text);
        var edit = Assert.Single(_telegram.Edits);
        Assert.Equal(77, edit.MessageId);
        Assert.Equal(OwnChat, edit.ChatId.Identifier);
        Assert.StartsWith("<b>Approved: tailoring your resume now</b>\n\n<b>Backend Developer</b>", edit.Text);
        Assert.Null(edit.ReplyMarkup);
    }

    [Fact]
    public async Task The_same_tap_again_changes_nothing_and_sends_no_new_content()
    {
        var jobId = await AddJobAsync(JobStatus.Notified);
        await HandleAsync(Tap($"go:{jobId}"));

        await HandleAsync(Tap($"go:{jobId}"));
        await HandleAsync(Tap($"nogo:{jobId}"));

        Assert.Equal(JobStatus.Approved, await StatusAsync(jobId));
        Assert.Single(_telegram.Edits.Select(e => (e.Text, e.ReplyMarkup)).Distinct());
        Assert.Equal("Already answered. Approved: tailoring your resume now", _telegram.Answers[^1].Text);
    }

    [Fact]
    public async Task No_go_declines_and_later_keeps_the_job_notified_with_its_buttons()
    {
        var declined = await AddJobAsync(JobStatus.Notified, score: 75);
        var later = await AddJobAsync(JobStatus.Notified, score: 85);

        await HandleAsync(Tap($"nogo:{declined}"));
        await HandleAsync(Tap($"later:{later}"));

        Assert.Equal(JobStatus.Declined, await StatusAsync(declined));
        Assert.Equal(JobStatus.Notified, await StatusAsync(later));
        Assert.StartsWith("<b>Declined</b>", _telegram.Edits[0].Text);
        Assert.StartsWith("<b>Later: kept in /pending or /manual</b>", _telegram.Edits[1].Text);
        var buttons = Assert.IsType<InlineKeyboardMarkup>(_telegram.Edits[1].ReplyMarkup);
        Assert.Equal([$"go:{later}", $"nogo:{later}", $"later:{later}"], buttons.InlineKeyboard.SelectMany(row => row).Select(b => b.CallbackData));

        await HandleAsync(Tap($"go:{later}"));

        Assert.Equal(JobStatus.Approved, await StatusAsync(later));
    }

    [Fact]
    public async Task A_forged_button_is_answered_and_changes_nothing()
    {
        var jobId = await AddJobAsync(JobStatus.Notified);

        await HandleAsync(Tap("go:abc"));
        await HandleAsync(Tap("go:999999"));

        Assert.Equal(JobStatus.Notified, await StatusAsync(jobId));
        Assert.All(_telegram.Answers, answer => Assert.Equal("That button no longer works.", answer.Text));
        Assert.Empty(_telegram.Edits);
    }

    [Fact]
    public async Task A_stranger_can_not_tap_or_command_and_gets_no_reply()
    {
        var jobId = await AddJobAsync(JobStatus.Notified);

        await HandleAsync(Tap($"go:{jobId}", chat: Stranger));
        await HandleAsync(Command("/scan", chat: Stranger));
        await HandleAsync(Command("/pause", chat: Stranger));

        Assert.Equal(JobStatus.Notified, await StatusAsync(jobId));
        Assert.Empty(_telegram.Requests);
        Assert.Empty(_jobs.Created);
        await using var db = _db.Create();
        Assert.False((await db.ScanSchedules.SingleAsync()).Paused);
    }

    [Fact]
    public async Task Start_before_setup_replies_with_the_chat_id_and_nothing_else_is_answered()
    {
        await HandleAsync(Command("/start", chat: Stranger), ownChat: 0);
        await HandleAsync(Command("/scan", chat: Stranger), ownChat: 0);

        var reply = Assert.Single(_telegram.Sent);
        Assert.Equal(Stranger, reply.ChatId.Identifier);
        Assert.Contains("This chat's ID is 666.", reply.Text);
        Assert.Contains("dotnet user-secrets set \"Telegram:ChatId\" \"666\"", reply.Text);
        Assert.Empty(_jobs.Created);
    }

    [Fact]
    public async Task Once_set_up_start_from_another_chat_gets_no_reply()
    {
        await HandleAsync(Command("/start", chat: Stranger));

        Assert.Empty(_telegram.Requests);

        await HandleAsync(Command("/start"));

        Assert.StartsWith("LeaveNow is connected.", Assert.Single(_telegram.Sent).Text);
    }

    [Fact]
    public async Task Scan_queues_a_scan_like_the_dashboard()
    {
        await HandleAsync(Command("/scan@leavenow_test_bot"));

        var job = Assert.Single(_jobs.Created);
        Assert.Equal(typeof(DiscoveryJobs), job.Type);
        Assert.Equal(nameof(DiscoveryJobs.ScanNowAsync), job.Method.Name);
        Assert.StartsWith("Scan queued.", Assert.Single(_telegram.Sent).Text);
    }

    [Fact]
    public async Task Pause_stops_the_recurring_tick_from_scanning_and_resume_clears_it()
    {
        await using (var db = _db.Create())
        {
            db.SavedSearches.Add(new SavedSearch { Keywords = "Backend" });
            await db.SaveChangesAsync();
        }

        await HandleAsync(Command("/pause"));

        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture { Pages = [[]] });
        await TickAsync(site);
        Assert.Empty(site.PagesRequested);
        await using (var db = _db.Create())
        {
            var schedule = await db.ScanSchedules.AsNoTracking().SingleAsync();
            Assert.True(schedule.Paused);
            Assert.Null(schedule.LastStartedAt);
        }

        await HandleAsync(Command("/resume"));

        await TickAsync(site);
        Assert.Equal([1], site.PagesRequested);
        Assert.Equal(
            ["Automatic scans are paused. /scan still runs one, and /resume starts them again.", "Automatic scans are on again."],
            _telegram.Sent.Select(s => s.Text));
    }

    private async Task TickAsync(FixtureJobSite site)
    {
        await using var db = _db.Create();
        var options = MsOptions.Create(new DiscoveryOptions());
        var random = new FixedRandom(0.5);
        var runner = new DiscoveryRunner(
            db, [site], new FakeBrowserSession(), new RecordingJobClient(), new RecordingDelay(), random, _clock, options, NullLogger<DiscoveryRunner>.Instance);
        await new DiscoveryJobs(db, runner, random, _clock, options).TickAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Pending_resends_notified_jobs_best_first_with_their_buttons()
    {
        var good = await AddJobAsync(JobStatus.Notified, score: 75, title: "Backend Developer");
        var best = await AddJobAsync(JobStatus.Notified, score: 90, title: "Platform Engineer");
        await AddJobAsync(JobStatus.Approved, score: 95, title: "Approved Already");
        await AddJobAsync(JobStatus.Scored, score: 99, title: "Not Sent Yet");

        await HandleAsync(Command("/pending"));

        var sent = _telegram.Sent;
        Assert.Equal(3, sent.Count);
        Assert.StartsWith("<b>Platform Engineer</b>", sent[0].Text);
        Assert.Equal($"go:{best}", Assert.IsType<InlineKeyboardMarkup>(sent[0].ReplyMarkup).InlineKeyboard.First().First().CallbackData);
        Assert.StartsWith("<b>Backend Developer</b>", sent[1].Text);
        Assert.Equal($"go:{good}", Assert.IsType<InlineKeyboardMarkup>(sent[1].ReplyMarkup).InlineKeyboard.First().First().CallbackData);
        Assert.Equal("Jobs LeaveNow can apply to itself, waiting for your answer: 2 above. /manual has the ones you apply to yourself.", sent[2].Text);
    }

    [Fact]
    public async Task Pending_with_nothing_waiting_says_so()
    {
        await HandleAsync(Command("/pending"));

        Assert.Equal(
            "No jobs LeaveNow can apply to itself are waiting for your answer. /manual has the ones you apply to yourself.",
            Assert.Single(_telegram.Sent).Text);
    }

    [Fact]
    public async Task Pending_holds_jobs_leavenow_applies_to_and_manual_holds_company_site_jobs_waiting_for_go()
    {
        var quick = await AddJobAsync(JobStatus.Notified, score: 85, title: "Quick Apply Job", applyType: ApplyType.InSite);
        var companySite = await AddJobAsync(JobStatus.Notified, score: 90, title: "Company Site Job", applyType: ApplyType.External);

        await HandleAsync(Command("/pending"));
        var pending = _telegram.Sent.ToList();
        await HandleAsync(Command("/manual"));
        var manual = _telegram.Sent.Skip(pending.Count).ToList();

        Assert.Equal(2, pending.Count);
        Assert.StartsWith("<b>Quick Apply Job</b>", pending[0].Text);
        Assert.Equal($"go:{quick}", Assert.IsType<InlineKeyboardMarkup>(pending[0].ReplyMarkup).InlineKeyboard.First().First().CallbackData);
        Assert.Equal(2, manual.Count);
        Assert.StartsWith("<b>Apply yourself: Company Site Job</b>", manual[0].Text);
        Assert.Equal($"go:{companySite}", Assert.IsType<InlineKeyboardMarkup>(manual[0].ReplyMarkup).InlineKeyboard.First().First().CallbackData);
        Assert.Equal(
            """
            Jobs you apply to yourself, on the company's site:
            Ready with a resume: none. Tap I applied on each one you finish.
            Waiting for GO: 1 above. GO tailors a resume for you.
            """.ReplaceLineEndings(),
            manual[1].Text!.ReplaceLineEndings());
    }

    [Fact]
    public async Task Status_names_each_status_count_the_scans_and_the_sites()
    {
        await AddJobAsync(JobStatus.Notified, score: 75);
        await AddJobAsync(JobStatus.Notified, score: 76);
        await AddJobAsync(JobStatus.Approved, score: 77);
        await HandleAsync(Command("/pause"));

        await HandleAsync(Command("/status"));

        var text = _telegram.Sent[^1].Text;
        Assert.Contains("Jobs: Notified 2, Approved 1", text);
        Assert.Contains("Last scan: none yet", text);
        Assert.Contains("Next scan: automatic scans are paused (/resume)", text);
        Assert.Contains("LinkedIn: active", text);
        Assert.Contains("JobStreet: active", text);
    }

    [Fact]
    public async Task The_bot_service_polls_updates_and_handles_each_once()
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:LeaveNow"] = _db.ConnectionString,
            ["Telegram:BotToken"] = "123456:not-a-real-token",
            ["Telegram:ChatId"] = OwnChat.ToString(),
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection().AddLogging().AddInfrastructure(configuration);
        services.AddSingleton<ITelegramBotClient>(_telegram);
        services.AddSingleton<IBackgroundJobClient>(_jobs);
        await using var provider = services.BuildServiceProvider();
        var bot = Assert.Single(provider.GetServices<IHostedService>().OfType<TelegramBotService>());

        _telegram.Push(Command("/scan"));
        await bot.StartAsync(CancellationToken.None);
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (_telegram.Sent.Count == 0 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(20);
            }

            await Task.Delay(200);
        }
        finally
        {
            await bot.StopAsync(CancellationToken.None);
        }

        Assert.StartsWith("Scan queued.", Assert.Single(_telegram.Sent).Text);
        Assert.Single(_jobs.Created);
    }

    private async Task<int> AddTailoredJobAsync(bool failed)
    {
        var jobId = await AddJobAsync(JobStatus.Approved);
        await using var db = _db.Create();
        var job = await db.Jobs.SingleAsync(j => j.Id == jobId);
        if (failed)
        {
            job.Fail("Unsupported: led a team of ten");
        }
        else
        {
            job.MoveTo(JobStatus.Tailored);
        }

        db.TailoredResumes.Add(new TailoredResume
        {
            JobPostingId = jobId,
            Content = new TailoredContent("", [], [], [], [], []),
            PdfPath = "resume.pdf",
            Verified = !failed,
            UnsupportedClaims = failed ? ["led a team of ten"] : [],
            CreatedAt = _clock.Now,
            SentAt = _clock.Now,
        });
        await db.SaveChangesAsync();
        return jobId;
    }

    private async Task PauseOnCaptchaAsync(JobSource site)
    {
        await using var db = _db.Create();
        var state = await db.SiteStates.SingleAsync(s => s.Site == site);
        state.RecordProblem(SiteProblem.Captcha, "CAPTCHA", _clock.Now, new Core.Discovery.DiscoveryPolicy());
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Solve_it_now_opens_the_captcha_window_and_takes_the_button_away()
    {
        await PauseOnCaptchaAsync(JobSource.LinkedIn);

        await HandleAsync(Tap("cap:LinkedIn"));

        var job = Assert.Single(_jobs.Created);
        Assert.Equal(typeof(LeaveNow.Infrastructure.Browser.CaptchaJobs), job.Type);
        Assert.Equal(nameof(LeaveNow.Infrastructure.Browser.CaptchaJobs.SolveAsync), job.Method.Name);
        Assert.Equal(JobSource.LinkedIn, job.Args[0]);
        var answer = Assert.Single(_telegram.Answers);
        Assert.StartsWith("Opening LinkedIn in the LeaveNow window", answer.Text);
        Assert.True(answer.ShowAlert);
        Assert.Null(Assert.Single(_telegram.MarkupEdits).ReplyMarkup);
    }

    [Theory]
    [InlineData("cap:LinkedIn")]
    [InlineData("cap:JobStreet")]
    public async Task Solve_it_now_on_a_site_not_paused_on_a_captcha_opens_nothing(string data)
    {
        await HandleAsync(Tap(data));

        Assert.Empty(_jobs.Created);
        Assert.EndsWith("isn't paused on a CAPTCHA any more.", Assert.Single(_telegram.Answers).Text);
    }

    [Fact]
    public async Task Coverletter_sends_the_jobs_cover_letter_pdf_and_nothing_else()
    {
        var jobId = await AddTailoredJobAsync(failed: false);
        var path = Path.Combine(Path.GetTempPath(), $"leavenow-cover-letter-{Guid.NewGuid():N}.pdf");
        await System.IO.File.WriteAllBytesAsync(path, [1, 2, 3]);
        try
        {
            await using (var db = _db.Create())
            {
                (await db.TailoredResumes.SingleAsync(r => r.JobPostingId == jobId)).CoverLetterPdfPath = path;
                await db.SaveChangesAsync();
            }

            await HandleAsync(Command($"/coverletter {jobId}"));
        }
        finally
        {
            System.IO.File.Delete(path);
        }

        var document = Assert.Single(_telegram.Documents);
        Assert.Equal((OwnChat, "Cover letter for Backend Developer at Acme"), (document.ChatId!.Identifier, document.Caption));
        Assert.Empty(_telegram.Sent);
    }

    [Theory]
    [InlineData("/coverletter", "Which job? Send /coverletter with its number, like /coverletter 123.")]
    [InlineData("/coverletter abc", "Which job? Send /coverletter with its number, like /coverletter 123.")]
    [InlineData("/coverletter 999", "There's no job 999.")]
    public async Task Coverletter_without_a_known_job_number_says_what_is_wrong(string command, string reply)
    {
        await HandleAsync(Command(command));

        Assert.Equal(reply, Assert.Single(_telegram.Sent).Text);
        Assert.Empty(_telegram.Documents);
    }

    [Fact]
    public async Task Coverletter_for_a_job_not_tailored_yet_or_without_a_letter_says_so()
    {
        var untailored = await AddJobAsync(JobStatus.Notified, score: 70);
        var withoutLetter = await AddTailoredJobAsync(failed: false);

        await HandleAsync(Command($"/coverletter {untailored}"));
        await HandleAsync(Command($"/coverletter #{withoutLetter}"));

        Assert.Equal(
            [
                $"Job {untailored} has no tailored resume yet, and its cover letter is written with it. Tap GO or Get resume on the job first.",
                $"Job {withoutLetter}'s resume was tailored without a cover letter. Tap Retry on it to tailor both again.",
            ],
            _telegram.Sent.Select(message => message.Text));
        Assert.Empty(_telegram.Documents);
    }

    private Update Reply(string text, int replyTo) => new()
    {
        Id = ++_updateId,
        Message = new Message
        {
            Id = 1000 + _updateId,
            Chat = new Chat { Id = OwnChat },
            Text = text,
            ReplyToMessage = new Message { Id = replyTo, Chat = new Chat { Id = OwnChat } },
        },
    };

    private async Task SetResumeMessageAsync(int jobId, int messageId)
    {
        await using var db = _db.Create();
        (await db.TailoredResumes.SingleAsync(r => r.JobPostingId == jobId)).TelegramMessageId = messageId;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_reply_to_a_resume_queues_its_enhance_with_the_note()
    {
        var jobId = await AddTailoredJobAsync(failed: false);
        await SetResumeMessageAsync(jobId, 555);

        await HandleAsync(Reply("Put the SAP work first", 555));

        var created = Assert.Single(_jobs.Created);
        Assert.Equal((typeof(TailoringJobs), nameof(TailoringJobs.EnhanceAsync)), (created.Type, created.Method.Name));
        Assert.Equal(new object[] { jobId, "Put the SAP work first" }, created.Args.Take(2));
        Assert.StartsWith($"Changing job {jobId}'s resume as you asked.", Assert.Single(_telegram.Sent).Text);
    }

    [Fact]
    public async Task Enhance_with_a_number_and_a_note_queues_the_same_enhance()
    {
        var jobId = await AddTailoredJobAsync(failed: true);

        await HandleAsync(Command($"/enhance #{jobId} Shorten the summary to two lines"));

        var created = Assert.Single(_jobs.Created);
        Assert.Equal(new object[] { jobId, "Shorten the summary to two lines" }, created.Args.Take(2));
    }

    [Theory]
    [InlineData("/enhance", "Which job, and what to change?")]
    [InlineData("/enhance abc", "Which job, and what to change?")]
    [InlineData("/enhance 999 put SAP first", "There's no job 999.")]
    [InlineData("/enhance 999", "What should change in job 999's resume?")]
    public async Task Enhance_without_a_known_job_or_a_note_says_what_is_wrong(string command, string reply)
    {
        await HandleAsync(Command(command));

        Assert.StartsWith(reply, Assert.Single(_telegram.Sent).Text);
        Assert.Empty(_jobs.Created);
    }

    [Fact]
    public async Task Enhance_on_a_job_without_a_resume_or_mid_tailoring_queues_nothing()
    {
        var notified = await AddJobAsync(JobStatus.Notified);
        var approved = await AddJobAsync(JobStatus.Approved, score: 70, title: "Platform Engineer");

        await HandleAsync(Command($"/enhance {notified} put SAP first"));
        await HandleAsync(Command($"/enhance {approved} put SAP first"));

        Assert.Empty(_jobs.Created);
        Assert.Equal(
            [
                $"Job {notified} has no tailored resume yet. Tap GO or Get resume on the job first.",
                $"Job {approved}'s resume is being tailored right now. Try again once it arrives.",
            ],
            _telegram.Sent.Select(message => message.Text));
    }

    [Fact]
    public async Task A_reply_to_any_other_message_says_what_replies_do()
    {
        await HandleAsync(Reply("Put the SAP work first", 4040));

        Assert.Empty(_jobs.Created);
        Assert.StartsWith("Reply to a resume to change it, or to a question to answer it.", Assert.Single(_telegram.Sent).Text);
    }

    [Fact]
    public async Task Go_queues_tailoring_for_the_approved_job()
    {
        var jobId = await AddJobAsync(JobStatus.Notified);

        await HandleAsync(Tap($"go:{jobId}"));

        var queued = Assert.Single(_jobs.Created);
        Assert.Equal(typeof(TailoringJobs), queued.Type);
        Assert.Equal(jobId, queued.Args[0]);
    }

    [Fact]
    public async Task Cancel_on_a_tailored_job_declines_it_once_and_edits_the_caption()
    {
        var jobId = await AddTailoredJobAsync(failed: false);

        await HandleAsync(Tap($"cancel:{jobId}"));
        await HandleAsync(Tap($"cancel:{jobId}"));

        Assert.Equal(JobStatus.Declined, await StatusAsync(jobId));
        Assert.Equal("Already answered. Declined", _telegram.Answers[^1].Text);
        Assert.Empty(_telegram.Edits);
        Assert.All(_telegram.CaptionEdits, edit =>
        {
            Assert.StartsWith("<b>Declined</b>\n\n<b>Resume for Backend Developer</b>", edit.Caption);
            Assert.Null(edit.ReplyMarkup);
        });
        Assert.Empty(_jobs.Created);
    }

    [Fact]
    public async Task Retry_on_a_failed_job_approves_it_and_queues_tailoring()
    {
        var jobId = await AddTailoredJobAsync(failed: true);

        await HandleAsync(Tap($"retry:{jobId}"));

        Assert.Equal(JobStatus.Approved, await StatusAsync(jobId));
        var queued = Assert.Single(_jobs.Created);
        Assert.Equal(typeof(TailoringJobs), queued.Type);
        Assert.Equal(jobId, queued.Args[0]);
        Assert.StartsWith("<b>Approved: tailoring your resume now</b>", Assert.Single(_telegram.CaptionEdits).Caption);
    }

    [Fact]
    public async Task Cancel_on_a_job_that_is_not_tailored_changes_nothing()
    {
        var jobId = await AddJobAsync(JobStatus.Notified);

        await HandleAsync(Tap($"cancel:{jobId}"));

        Assert.Equal(JobStatus.Notified, await StatusAsync(jobId));
        Assert.Empty(_jobs.Created);
    }
}
