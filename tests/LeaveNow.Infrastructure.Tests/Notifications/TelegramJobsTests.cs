using System.Reflection;
using Hangfire;
using Hangfire.States;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Scoring;
using LeaveNow.Infrastructure.Tests.Discovery;
using LeaveNow.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Notifications;

public sealed class TelegramJobsTests : IDisposable
{
    private const long ChatId = 4242;

    private readonly TestDb _db = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeTelegramClient _telegram = new();
    private readonly RecordingDelay _delay = new();

    public void Dispose() => _db.Dispose();

    private async Task<int> AddScoredJobAsync(string title, int score)
    {
        await using var db = _db.Create();
        var job = new JobPosting { ExternalId = title, Title = title, Company = "Acme", Url = $"https://www.linkedin.com/jobs/view/{score}" };
        job.MoveTo(JobStatus.Screened);
        job.ApplyScoring(new ScoringDecision(JobStatus.Scored, score));
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        db.JobScores.Add(JobScore.Full(job.Id, new FullScore(new ScoreBreakdown(score, score, score, score), ["C#"], ["Go"], "test-model"), _clock.Now));
        await db.SaveChangesAsync();
        return job.Id;
    }

    private async Task FlushAsync()
    {
        await using var db = _db.Create();
        var notifier = new TelegramNotifier(MsOptions.Create(new TelegramOptions { BotToken = "1:test", ChatId = ChatId }), _telegram);
        await new TelegramJobs(db, notifier, _delay, _clock, NullLogger<TelegramJobs>.Instance).FlushAsync(CancellationToken.None);
    }

    private async Task<JobStatus> StatusAsync(int jobId)
    {
        await using var db = _db.Create();
        return (await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId)).Status;
    }

    private static string[] ButtonData(object? markup) =>
        Assert.IsType<InlineKeyboardMarkup>(markup).InlineKeyboard.SelectMany(row => row).Select(button => button.CallbackData!).ToArray();

    [Fact]
    public async Task Scored_jobs_are_sent_best_first_with_their_buttons_and_become_notified()
    {
        var good = await AddScoredJobAsync("Backend Developer", 75);
        var best = await AddScoredJobAsync("Platform Engineer", 90);

        await FlushAsync();

        var sent = _telegram.Sent;
        Assert.Equal(2, sent.Count);
        Assert.All(sent, message =>
        {
            Assert.Equal(ChatId, message.ChatId.Identifier);
            Assert.Equal(ParseMode.Html, message.ParseMode);
        });
        Assert.StartsWith("<b>Platform Engineer</b>", sent[0].Text);
        Assert.Contains("Score <b>90</b>", sent[0].Text);
        Assert.Equal([$"go:{best}", $"nogo:{best}", $"later:{best}"], ButtonData(sent[0].ReplyMarkup));
        Assert.StartsWith("<b>Backend Developer</b>", sent[1].Text);
        Assert.Equal([$"go:{good}", $"nogo:{good}", $"later:{good}"], ButtonData(sent[1].ReplyMarkup));
        Assert.Equal(JobStatus.Notified, await StatusAsync(best));
        Assert.Equal(JobStatus.Notified, await StatusAsync(good));
        Assert.Equal([TelegramJobs.SendGap], _delay.Waits);
    }

    [Theory]
    [InlineData(ApplyType.External, "Get resume", "Skip", "Later")]
    [InlineData(ApplyType.InSite, "GO", "NO GO", "Later")]
    [InlineData(ApplyType.Unknown, "GO", "NO GO", "Later")]
    public void A_company_site_alert_offers_a_resume_instead_of_go(ApplyType applyType, string go, string noGo, string later)
    {
        var alert = new JobAlert(5, "Backend Developer", "Acme", null, null, "https://example.test/5", 80, null, [], [], JobSource.JobStreet, applyType);

        var buttons = TelegramNotifier.Buttons(alert).InlineKeyboard.Single().ToArray();

        Assert.Equal([go, noGo, later], buttons.Select(b => b.Text));
        Assert.Equal(["go:5", "nogo:5", "later:5"], buttons.Select(b => b.CallbackData));
    }

    [Fact]
    public async Task A_failed_send_leaves_the_job_scored_and_the_next_flush_sends_it()
    {
        var jobId = await AddScoredJobAsync("Backend Developer", 75);
        _telegram.Unreachable = true;

        await FlushAsync();

        Assert.Equal(JobStatus.Scored, await StatusAsync(jobId));

        _telegram.Unreachable = false;
        await FlushAsync();

        Assert.Equal(2, _telegram.Sent.Count);
        Assert.Equal(JobStatus.Notified, await StatusAsync(jobId));
    }

    [Fact]
    public async Task Two_flushes_in_a_row_send_each_alert_once()
    {
        await AddScoredJobAsync("Backend Developer", 75);
        await AddScoredJobAsync("Platform Engineer", 90);

        await FlushAsync();
        await FlushAsync();

        Assert.Equal(2, _telegram.Sent.Count);
    }

    [Fact]
    public async Task A_notice_is_sent_once_as_plain_text()
    {
        await using (var db = _db.Create())
        {
            var linkedIn = await db.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn);
            linkedIn.RecordProblem(SiteProblem.LoggedOut, "Login page", _clock.Now, new Core.Discovery.DiscoveryPolicy());
            db.Notices.Add(Notice.SitePaused(linkedIn, _clock.Now));
            await db.SaveChangesAsync();
        }

        await FlushAsync();
        await FlushAsync();

        var sent = Assert.Single(_telegram.Sent);
        Assert.Equal(ParseMode.None, sent.ParseMode);
        Assert.StartsWith("LinkedIn is paused. It showed its login page.", sent.Text);
        Assert.Null(sent.ReplyMarkup);
        await using var fresh = _db.Create();
        Assert.Equal(_clock.Now, (await fresh.Notices.SingleAsync()).SentAt);
    }

    [Fact]
    public async Task A_captcha_pause_notice_comes_with_a_solve_it_now_button()
    {
        await using (var db = _db.Create())
        {
            var jobStreet = await db.SiteStates.SingleAsync(s => s.Site == JobSource.JobStreet);
            jobStreet.RecordProblem(SiteProblem.Captcha, "CAPTCHA", _clock.Now, new Core.Discovery.DiscoveryPolicy());
            db.Notices.Add(Notice.SitePaused(jobStreet, _clock.Now));
            await db.SaveChangesAsync();
        }

        await FlushAsync();

        var sent = Assert.Single(_telegram.Sent);
        Assert.StartsWith("JobStreet is paused. It showed a CAPTCHA", sent.Text);
        Assert.Contains("never solves itself", sent.Text);
        var button = Assert.IsType<InlineKeyboardMarkup>(sent.ReplyMarkup).InlineKeyboard.Single().Single();
        Assert.Equal("Solve it now", button.Text);
        Assert.Equal("cap:JobStreet", button.CallbackData);
    }

    [Fact]
    public async Task Two_scoring_failures_on_the_same_day_add_one_claude_warning()
    {
        await using (var db = _db.Create())
        {
            Assert.True(await ScoringFailureFilter.AddClaudeWarningAsync(db, "Rate limited", _clock, CancellationToken.None));
        }

        _clock.Advance(TimeSpan.FromMinutes(30));
        await using (var db = _db.Create())
        {
            Assert.False(await ScoringFailureFilter.AddClaudeWarningAsync(db, "Rate limited again", _clock, CancellationToken.None));
        }

        _clock.Advance(TimeSpan.FromDays(1));
        await using (var db = _db.Create())
        {
            Assert.True(await ScoringFailureFilter.AddClaudeWarningAsync(db, "Still failing", _clock, CancellationToken.None));
        }

        await using var fresh = _db.Create();
        var texts = await fresh.Notices.OrderBy(n => n.Id).Select(n => n.Text).ToListAsync();
        Assert.Equal(2, texts.Count);
        Assert.EndsWith("Last error: Rate limited", texts[0]);
        Assert.EndsWith("Last error: Still failing", texts[1]);
    }

    [Fact]
    public void Only_a_scoring_job_that_fails_for_good_warns()
    {
        var failed = new FailedState(new InvalidOperationException("Claude said no"));

        Assert.True(ScoringFailureFilter.IsFinalScoringFailure(typeof(ScoringJobs), failed, out var error));
        Assert.Equal("Claude said no", error);
        Assert.False(ScoringFailureFilter.IsFinalScoringFailure(typeof(ScoringJobs), new ScheduledState(TimeSpan.FromMinutes(1)), out _));
        Assert.False(ScoringFailureFilter.IsFinalScoringFailure(typeof(TelegramJobs), failed, out _));
    }

    private ServiceProvider BuildServices(Dictionary<string, string?> settings)
    {
        settings["ConnectionStrings:LeaveNow"] = _db.ConnectionString;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection().AddLogging().AddInfrastructure(configuration).BuildServiceProvider();
    }

    [Fact]
    public async Task Without_a_bot_token_the_flush_does_nothing_and_jobs_stay_scored()
    {
        var jobId = await AddScoredJobAsync("Backend Developer", 75);
        await using var services = BuildServices(new() { ["Telegram:ChatId"] = "4242" });
        await using var scope = services.CreateAsyncScope();

        Assert.False(scope.ServiceProvider.GetRequiredService<INotifier>().IsConfigured);
        await scope.ServiceProvider.GetRequiredService<TelegramJobs>().FlushAsync(CancellationToken.None);

        Assert.Equal(JobStatus.Scored, await StatusAsync(jobId));
    }

    [Fact]
    public async Task With_a_bot_token_and_a_chat_id_the_notifier_is_configured()
    {
        await using var services = BuildServices(new() { ["Telegram:BotToken"] = "123456:not-a-real-token", ["Telegram:ChatId"] = "4242" });

        Assert.True(services.GetRequiredService<INotifier>().IsConfigured);
    }

    [Fact]
    public void Runs_on_the_general_queue_one_at_a_time_without_retries()
    {
        var method = typeof(TelegramJobs).GetMethod(nameof(TelegramJobs.FlushAsync))!;

        Assert.Equal("default", method.GetCustomAttribute<QueueAttribute>()!.Queue);
        Assert.NotNull(method.GetCustomAttribute<DisableConcurrentExecutionAttribute>());
        Assert.Equal(0, method.GetCustomAttribute<AutomaticRetryAttribute>()!.Attempts);
    }
}
