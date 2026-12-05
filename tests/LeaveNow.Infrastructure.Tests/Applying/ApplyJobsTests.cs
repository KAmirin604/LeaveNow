using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Screening;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Core.Tailoring;
using LeaveNow.Infrastructure.Applying;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Infrastructure.Sites;
using LeaveNow.Infrastructure.Tailoring;
using LeaveNow.Infrastructure.Tests.Discovery;
using LeaveNow.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using QuestPDF.Infrastructure;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Applying;

public sealed class ApplyJobsTests : IDisposable
{
    public const string Authorised = "Are you authorised to work in Malaysia?";
    public const string HeardFrom = "How did you hear about this job?";

    /// <summary>Steps, a prefilled field, a choice the bank knows, one it may not, and a file upload (decision 8).</summary>
    public static readonly List<FormStep> Form =
    [
        new()
        {
            Fields =
            [
                new FormField { Id = "name", Label = "Full name", Kind = FieldKind.Text, Required = true },
                new FormField { Id = "email", Label = "Email", Kind = FieldKind.Text, Required = true, Value = "prefilled@example.com" },
            ],
        },
        new()
        {
            Fields =
            [
                new FormField { Id = "salary", Label = "Expected salary (MYR)", Kind = FieldKind.Number, Required = true },
                new FormField { Id = "authorised", Label = Authorised, Kind = FieldKind.Radio, Required = true, Options = ["Yes", "No"] },
                new FormField { Id = "source", Label = HeardFrom, Kind = FieldKind.Select, Required = true, Options = ["LinkedIn", "A friend", "Company website"] },
            ],
        },
        new() { Fields = [new FormField { Id = "resume", Label = "Resume", Kind = FieldKind.File, Required = true }] },
    ];

    private readonly TestDb _db = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 4, 3, 0, 0, TimeSpan.Zero));
    private readonly RecordingJobClient _jobs = new();
    private readonly FakeBrowserSession _browser = new();
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), $"leavenow-apply-{Guid.NewGuid():N}");

    public ApplyJobsTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public void Dispose()
    {
        _db.Dispose();
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }

    private FixtureJobSite Site(SiteProblem? problem = null, bool unconfirmed = false) =>
        new(JobSource.LinkedIn, new SiteFixture { ApplyForm = Form, ApplyProblem = problem, SubmitUnconfirmed = unconfirmed });

    private async Task<int> AddTailoredJobAsync(ApplyType applyType = ApplyType.InSite, bool dryRunOnly = true, bool bankKnowsAll = true)
    {
        await using var db = _db.Create();
        if (!await db.Profiles.AnyAsync())
        {
            db.Profiles.Add(new UserProfile { Data = new ProfileData { Contact = new ContactInfo { FullName = "Aisha Rahman", Email = "aisha@example.com" } } });
            db.Preferences.Add(new JobPreferences { ExpectedMonthlySalary = 9000 });
            await AddAnswerAsync(db, Authorised, "Yes");
            if (bankKnowsAll)
            {
                await AddAnswerAsync(db, HeardFrom, "LinkedIn");
            }
        }

        (await db.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn)).DryRunOnly = dryRunOnly;
        var job = new JobPosting
        {
            ExternalId = Guid.NewGuid().ToString(),
            Title = "Backend Developer",
            Company = "Acme",
            Url = $"https://example.com/jobs/{Guid.NewGuid():N}",
            ApplyType = applyType,
        };
        job.ApplyScreening(ScreeningResult.Pass);
        job.ApplyScoring(new ScoringDecision(JobStatus.BelowThreshold, 60));
        job.MoveTo(JobStatus.Approved);
        job.MoveTo(JobStatus.Tailored);
        db.Jobs.Add(job);
        await db.SaveChangesAsync();

        var pdf = Path.Combine(_dataDirectory, "resumes", $"{job.Id}.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(pdf)!);
        await File.WriteAllBytesAsync(pdf, [1, 2, 3]);
        db.TailoredResumes.Add(new TailoredResume
        {
            JobPostingId = job.Id,
            Content = new TailoredContent("Summary", [], [], [], [], []),
            PdfPath = pdf,
            Verified = true,
            CreatedAt = _clock.Now.AddMinutes(-20),
        });
        await db.SaveChangesAsync();
        return job.Id;
    }

    private static async Task AddAnswerAsync(LeaveNowDbContext db, string question, string answer)
    {
        var entry = new AnswerBankEntry { Answer = answer, Source = AnswerSource.Settings };
        entry.SetQuestion(question);
        db.AnswerBank.Add(entry);
        await db.SaveChangesAsync();
    }

    private async Task TickAsync(FixtureJobSite site)
    {
        await using var db = _db.Create();
        var storage = MsOptions.Create(new StorageOptions { DataDirectory = _dataDirectory });
        var notifier = new TelegramNotifier(MsOptions.Create(new TelegramOptions()));
        await new ApplyJobs(
                db, [site], _browser, notifier, _jobs, new FixedRandom(0), _clock,
                MsOptions.Create(new PipelineOptions()), MsOptions.Create(new DiscoveryOptions()), storage,
                NullLogger<ApplyJobs>.Instance)
            .TickAsync(CancellationToken.None);
    }

    private async Task<(JobPosting Job, List<ApplicationAttempt> Attempts, List<PendingQuestion> Questions)> LoadAsync(int jobId)
    {
        await using var db = _db.Create();
        return (
            await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId),
            await db.ApplicationAttempts.AsNoTracking().Where(a => a.JobPostingId == jobId).OrderBy(a => a.Id).ToListAsync(),
            await db.PendingQuestions.AsNoTracking().Where(q => q.JobPostingId == jobId).ToListAsync());
    }

    [Fact]
    public async Task A_dry_run_fills_the_form_stops_before_submit_and_is_not_repeated()
    {
        var jobId = await AddTailoredJobAsync(dryRunOnly: true);
        var site = Site();

        await TickAsync(site);
        _clock.Advance(TimeSpan.FromMinutes(10));
        await TickAsync(site);

        var (job, attempts, _) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.Tailored, job.Status);
        var attempt = Assert.Single(attempts);
        Assert.Equal((ApplyOutcome.DryRun, true, null), (attempt.Outcome, attempt.DryRun, attempt.SubmitPressedAt));
        Assert.Equal(Path.Combine(_dataDirectory, "screenshots", $"{jobId}-{attempt.Id}.png"), attempt.ScreenshotPath);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], (await File.ReadAllBytesAsync(attempt.ScreenshotPath!))[..4]);
        Assert.Single(site.FormsOpened);
        Assert.Empty(site.Submitted);
        Assert.Contains(_jobs.Created, created => created.Type == typeof(TelegramJobs));
    }

    [Fact]
    public async Task With_dry_run_off_the_job_ends_applied_with_one_attempt_and_the_bank_answers_marked_used()
    {
        var jobId = await AddTailoredJobAsync(dryRunOnly: false);
        var site = Site();

        await TickAsync(site);

        var (job, attempts, _) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.Applied, job.Status);
        var attempt = Assert.Single(attempts);
        Assert.Equal((ApplyOutcome.Applied, false, _clock.Now.AddMinutes(3), _clock.Now), (attempt.Outcome, attempt.DryRun, attempt.NextApplyAt, attempt.SubmitPressedAt));
        Assert.True(File.Exists(attempt.ScreenshotPath));
        Assert.Equal([job.Url], site.Submitted);
        await using var db = _db.Create();
        Assert.All(await db.AnswerBank.ToListAsync(), entry => Assert.Equal(_clock.Now, entry.LastUsedAt));
    }

    [Fact]
    public async Task An_unknown_required_question_is_asked_the_form_is_never_submitted_and_the_answer_lets_the_next_tick_apply()
    {
        var jobId = await AddTailoredJobAsync(dryRunOnly: false, bankKnowsAll: false);
        var site = Site();

        await TickAsync(site);

        var (job, attempts, questions) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.Tailored, job.Status);
        Assert.Equal(ApplyOutcome.NeedsAnswer, Assert.Single(attempts).Outcome);
        var question = Assert.Single(questions);
        Assert.Equal((HeardFrom, FieldKind.Select, true), (question.Question, question.Kind, question.IsOpen));
        Assert.Equal(["LinkedIn", "A friend", "Company website"], question.Options);
        Assert.Empty(site.Submitted);

        _clock.Advance(TimeSpan.FromMinutes(10));
        await TickAsync(site);
        Assert.Single((await LoadAsync(jobId)).Attempts);

        await using (var db = _db.Create())
        {
            var open = await db.PendingQuestions.SingleAsync();
            await AddAnswerAsync(db, open.Question, open.Accept("a friend", _clock.Now)!);
        }

        await TickAsync(site);

        (job, attempts, _) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.Applied, job.Status);
        Assert.Equal([ApplyOutcome.NeedsAnswer, ApplyOutcome.Applied], attempts.Select(a => a.Outcome!.Value));
        Assert.Single(site.Submitted);
    }

    [Fact]
    public async Task An_unconfirmed_submit_sends_the_job_to_the_user_and_is_never_tried_again()
    {
        var jobId = await AddTailoredJobAsync(dryRunOnly: false);
        var site = Site(unconfirmed: true);

        await TickAsync(site);
        _clock.Advance(TimeSpan.FromMinutes(30));
        await TickAsync(site);

        var (job, attempts, _) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.NeedsManual, job.Status);
        var attempt = Assert.Single(attempts);
        Assert.Equal((ApplyOutcome.Unconfirmed, "After Submit the page was still the review step."), (attempt.Outcome, attempt.Error));
        Assert.True(File.Exists(attempt.ScreenshotPath));
        Assert.True(attempt.CountsTowardCap);
        Assert.Single(site.FormsOpened);
        Assert.Contains(_jobs.Created, created => created.Type == typeof(TelegramJobs));
    }

    [Fact]
    public async Task An_error_after_a_submit_sends_the_job_to_the_user_and_is_never_tried_again()
    {
        var jobId = await AddTailoredJobAsync(dryRunOnly: false);
        await File.WriteAllBytesAsync(Path.Combine(_dataDirectory, "screenshots"), []);
        var site = Site();

        await TickAsync(site);
        _clock.Advance(TimeSpan.FromMinutes(30));
        await TickAsync(site);

        var (job, attempts, _) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.NeedsManual, job.Status);
        var attempt = Assert.Single(attempts);
        Assert.Equal(ApplyOutcome.Unconfirmed, attempt.Outcome);
        Assert.StartsWith("Error after Submit was pressed", attempt.Error);
        Assert.Equal([job.Url], site.Submitted);
        Assert.Contains(_jobs.Created, created => created.Type == typeof(TelegramJobs));
        await using var db = _db.Create();
        Assert.Equal(0, (await db.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn)).ConsecutiveFailures);
    }

    [Fact]
    public async Task An_external_job_goes_to_the_user_without_opening_a_form()
    {
        var jobId = await AddTailoredJobAsync(ApplyType.External, dryRunOnly: false);
        var site = Site();

        await TickAsync(site);

        var (job, attempts, _) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.NeedsManual, job.Status);
        Assert.Equal((ApplyOutcome.NeedsManual, null), (Assert.Single(attempts).Outcome, attempts[0].NextApplyAt));
        Assert.Empty(site.FormsOpened);
    }

    [Fact]
    public async Task A_throwing_site_ends_failed_with_the_error_and_a_screenshot_and_counts_a_site_failure()
    {
        var jobId = await AddTailoredJobAsync(dryRunOnly: false);
        _browser.Screenshot = [0x89, 1, 2];

        await TickAsync(Site(SiteProblem.PageFailed));

        var (job, attempts, _) = await LoadAsync(jobId);
        Assert.Equal((JobStatus.Failed, JobStatus.Tailored), (job.Status, job.RetryTo));
        Assert.Contains("apply form shows a PageFailed page", job.FailReason);
        var attempt = Assert.Single(attempts);
        Assert.Equal(ApplyOutcome.Failed, attempt.Outcome);
        Assert.Equal(job.FailReason, attempt.Error);
        Assert.Equal([0x89, 1, 2], await File.ReadAllBytesAsync(attempt.ScreenshotPath!));
        Assert.Equal(["LinkedIn-apply"], _browser.DebugCaptures);
        await using var db = _db.Create();
        Assert.Equal(1, (await db.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn)).ConsecutiveFailures);
    }

    [Fact]
    public async Task An_interrupted_form_is_cancelled_and_started_again_from_the_beginning()
    {
        var jobId = await AddTailoredJobAsync(dryRunOnly: false);
        await using (var db = _db.Create())
        {
            var job = await db.Jobs.SingleAsync();
            job.MoveTo(JobStatus.Applying);
            db.ApplicationAttempts.Add(ApplicationAttempt.Start(jobId, dryRun: false, _clock.Now.AddMinutes(-30)));
            await db.SaveChangesAsync();
        }

        var site = Site();
        await TickAsync(site);
        Assert.Equal(JobStatus.Tailored, (await LoadAsync(jobId)).Job.Status);

        _clock.Advance(TimeSpan.FromMinutes(3));
        await TickAsync(site);

        var (applied, attempts, _) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.Applied, applied.Status);
        Assert.Equal([ApplyOutcome.Cancelled, ApplyOutcome.Applied], attempts.Select(a => a.Outcome!.Value));
    }

    [Fact]
    public async Task A_form_interrupted_after_submit_was_pressed_is_unconfirmed_sent_to_the_user_and_never_tried_again()
    {
        var jobId = await AddTailoredJobAsync(dryRunOnly: false);
        await using (var db = _db.Create())
        {
            var applying = await db.Jobs.SingleAsync();
            applying.MoveTo(JobStatus.Applying);
            var attempt = ApplicationAttempt.Start(jobId, dryRun: false, _clock.Now.AddMinutes(-30));
            attempt.SubmitPressedAt = _clock.Now.AddMinutes(-29);
            db.ApplicationAttempts.Add(attempt);
            await db.SaveChangesAsync();
        }

        var site = Site();
        await TickAsync(site);
        _clock.Advance(TimeSpan.FromMinutes(30));
        await TickAsync(site);

        var (job, attempts, _) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.NeedsManual, job.Status);
        var interrupted = Assert.Single(attempts);
        Assert.Equal((ApplyOutcome.Unconfirmed, null), (interrupted.Outcome, interrupted.NotifiedAt));
        Assert.Empty(site.FormsOpened);
        Assert.Contains(_jobs.Created, created => created.Type == typeof(TelegramJobs));
    }
}
