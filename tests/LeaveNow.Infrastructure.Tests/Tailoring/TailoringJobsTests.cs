using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Resumes;
using LeaveNow.Infrastructure.Scoring;
using LeaveNow.Infrastructure.Tailoring;
using LeaveNow.Infrastructure.Tests.Discovery;
using LeaveNow.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using QuestPDF.Infrastructure;
using Telegram.Bot.Requests;
using Telegram.Bot.Types.ReplyMarkups;
using UglyToad.PdfPig;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Tailoring;

public sealed class TailoringJobsTests : IDisposable
{
    private const long ChatId = 4242;
    private const string NoClaims = """{ "unsupported": [] }""";
    private const string OneClaim = """{ "unsupported": [{ "claim": "led its team of four", "reason": "stronger than the profile" }] }""";

    private readonly TestDb _db = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero));
    private readonly RecordingJobClient _jobs = new();
    private readonly FakeTelegramClient _telegram = new();
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), $"leavenow-tailoring-{Guid.NewGuid():N}");

    public TailoringJobsTests()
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

    private async Task<int> AddApprovedJobAsync(ApplyType applyType = ApplyType.InSite, List<string>? missing = null)
    {
        await using var db = _db.Create();
        db.Profiles.Add(new UserProfile { Data = ClaudeResumeTailorTests.Profile });
        var job = new JobPosting { ExternalId = "li-1", Title = "Backend Developer", Company = "Acme", Url = "https://jobs.example/1", Description = "Build APIs in C#.", ApplyType = applyType };
        job.MoveTo(JobStatus.Screened);
        job.ApplyScoring(new ScoringDecision(JobStatus.Scored, 80));
        job.MoveTo(JobStatus.Notified);
        job.MoveTo(JobStatus.Approved);
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        db.JobScores.Add(JobScore.Full(job.Id, new FullScore(new ScoreBreakdown(80, 80, 80, 80), ["C#"], missing ?? ["Kubernetes"], "test-model"), _clock.Now));
        await db.SaveChangesAsync();
        return job.Id;
    }

    private async Task TailorAsync(int jobId, FakeClaudeJsonClient claude)
    {
        await using var db = _db.Create();
        var tailor = new ClaudeResumeTailor(claude, MsOptions.Create(new ClaudeOptions { WritingModel = "test-writing-model" }));
        var storage = MsOptions.Create(new StorageOptions { DataDirectory = _dataDirectory });
        await new TailoringJobs(db, tailor, new QuestPdfResumeRenderer(), _jobs, _clock, storage).TailorAsync(jobId, CancellationToken.None);
    }

    private async Task EnhanceAsync(int jobId, string note, FakeClaudeJsonClient claude)
    {
        await using var db = _db.Create();
        var tailor = new ClaudeResumeTailor(claude, MsOptions.Create(new ClaudeOptions { WritingModel = "test-writing-model" }));
        var storage = MsOptions.Create(new StorageOptions { DataDirectory = _dataDirectory });
        await new TailoringJobs(db, tailor, new QuestPdfResumeRenderer(), _jobs, _clock, storage).EnhanceAsync(jobId, note, CancellationToken.None);
    }

    private async Task FlushAsync()
    {
        await using var db = _db.Create();
        var notifier = new TelegramNotifier(MsOptions.Create(new TelegramOptions { BotToken = "1:test", ChatId = ChatId }), _telegram);
        await new TelegramJobs(db, notifier, new RecordingDelay(), _clock, NullLogger<TelegramJobs>.Instance).FlushAsync(CancellationToken.None);
    }

    private async Task<(JobPosting Job, TailoredResume? Resume)> LoadAsync(int jobId)
    {
        await using var db = _db.Create();
        return (await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId),
            await db.TailoredResumes.AsNoTracking().SingleOrDefaultAsync(r => r.JobPostingId == jobId));
    }

    private static string[] ButtonData(object? markup) =>
        Assert.IsType<InlineKeyboardMarkup>(markup).InlineKeyboard.SelectMany(row => row).Select(button => button.CallbackData!).ToArray();

    private const string CoverLetterCaption = "Cover letter for Backend Developer at Acme";

    [Fact]
    public async Task Clean_content_ends_tailored_with_a_resume_and_a_cover_letter_and_only_the_resume_is_sent()
    {
        var jobId = await AddApprovedJobAsync();

        await TailorAsync(jobId, new FakeClaudeJsonClient(ClaudeResumeTailorTests.TailorReply, NoClaims));

        var (job, resume) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.Tailored, job.Status);
        Assert.NotNull(resume);
        Assert.True(resume.Verified);
        Assert.Equal(Path.Combine(_dataDirectory, "resumes", $"{jobId}.pdf"), resume.PdfPath);
        Assert.Equal(Path.Combine(_dataDirectory, "resumes", $"{jobId}-cover-letter.pdf"), resume.CoverLetterPdfPath);
        using (var pdf = PdfDocument.Open(resume.PdfPath))
        {
            Assert.InRange(pdf.NumberOfPages, 1, 2);
        }

        var letter = PdfText.Extract(await File.ReadAllBytesAsync(resume.CoverLetterPdfPath!));
        Assert.Contains("Dear Hiring Manager,", letter);
        Assert.Contains("Thank you for your time.", letter);
        Assert.Contains(_jobs.Created, created => created.Type == typeof(TelegramJobs));

        await FlushAsync();
        await FlushAsync();

        var document = Assert.Single(_telegram.Documents);
        Assert.Equal(ChatId, document.ChatId!.Identifier);
        Assert.Contains("Kubernetes", document.Caption);
        Assert.Equal([$"cancel:{jobId}"], ButtonData(document.ReplyMarkup));
        Assert.NotNull((await LoadAsync(jobId)).Resume!.SentAt);
    }

    [Fact]
    public async Task A_company_site_job_gets_only_its_resume_with_a_pointer_to_coverletter()
    {
        var jobId = await AddApprovedJobAsync(ApplyType.External);
        await TailorAsync(jobId, new FakeClaudeJsonClient(ClaudeResumeTailorTests.TailorReply, NoClaims));

        await FlushAsync();

        var document = Assert.Single(_telegram.Documents);
        Assert.Contains("Apply there yourself", document.Caption);
        Assert.Contains($"/coverletter {jobId}", document.Caption);
        Assert.Contains("Reply to this message to change the resume", document.Caption);
        Assert.NotEqual(CoverLetterCaption, document.Caption);
    }

    [Fact]
    public async Task A_missing_skill_the_profile_now_has_is_neither_forbidden_nor_reported()
    {
        var jobId = await AddApprovedJobAsync(missing: ["Kubernetes", "PostgreSQL"]);
        var claude = new FakeClaudeJsonClient(ClaudeResumeTailorTests.TailorReply, NoClaims);

        await TailorAsync(jobId, claude);
        await FlushAsync();

        var message = claude.Requests.First().UserMessage.ReplaceLineEndings("\n");
        Assert.Contains("<missing_skills>\n- Kubernetes\n</missing_skills>", message);
        var caption = Assert.Single(_telegram.Documents).Caption!;
        Assert.Contains("Kubernetes", caption);
        Assert.DoesNotContain("PostgreSQL", caption);
    }

    [Fact]
    public async Task Enhancing_follows_every_note_keeps_the_status_and_sends_the_new_resume_alone()
    {
        var jobId = await AddApprovedJobAsync();
        await TailorAsync(jobId, new FakeClaudeJsonClient(ClaudeResumeTailorTests.TailorReply, NoClaims));
        await FlushAsync();
        var claude = new FakeClaudeJsonClient(ClaudeResumeTailorTests.TailorReply, NoClaims, ClaudeResumeTailorTests.TailorReply, NoClaims);

        await EnhanceAsync(jobId, " Put the payments API first ", claude);
        await EnhanceAsync(jobId, "Shorten the summary", claude);
        await FlushAsync();

        var (job, resume) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.Tailored, job.Status);
        Assert.Equal(["Put the payments API first", "Shorten the summary"], resume!.Notes);
        var prompts = claude.Requests.Where(r => r.SystemPrompt == TailoringPrompts.TailorSystem).Select(r => r.UserMessage.ReplaceLineEndings("\n")).ToList();
        Assert.Contains("<candidate_notes>\n- Put the payments API first\n</candidate_notes>", prompts[0]);
        Assert.Contains("<candidate_notes>\n- Put the payments API first\n- Shorten the summary\n</candidate_notes>", prompts[1]);
        Assert.Equal(2, _telegram.Documents.Count);
        Assert.Contains("Updated with your 2 notes.", _telegram.Documents[1].Caption);
        Assert.Equal([$"cancel:{jobId}"], ButtonData(_telegram.Documents[1].ReplyMarkup));
    }

    [Fact]
    public async Task An_enhance_the_profile_cant_support_keeps_the_old_resume_and_says_what_was_refused()
    {
        var jobId = await AddApprovedJobAsync();
        await TailorAsync(jobId, new FakeClaudeJsonClient(ClaudeResumeTailorTests.TailorReply, NoClaims));
        await FlushAsync();
        var before = await LoadAsync(jobId);

        await EnhanceAsync(jobId, "Say I led the team", new FakeClaudeJsonClient(ClaudeResumeTailorTests.TailorReply, OneClaim, ClaudeResumeTailorTests.TailorReply, OneClaim));
        await FlushAsync();

        var (job, resume) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.Tailored, job.Status);
        Assert.Empty(resume!.Notes);
        Assert.True(resume.Verified);
        Assert.Equal(before.Resume!.CreatedAt, resume.CreatedAt);
        Assert.Single(_telegram.Documents);
        var notice = Assert.Single(_telegram.Sent).Text;
        Assert.Contains("led its team of four (stronger than the profile)", notice);
        Assert.Contains("unchanged", notice);
    }

    [Fact]
    public async Task Enhancing_a_job_still_being_tailored_only_says_so()
    {
        var jobId = await AddApprovedJobAsync();
        var claude = new FakeClaudeJsonClient();

        await EnhanceAsync(jobId, "Put SAP first", claude);
        await FlushAsync();

        Assert.Empty(claude.Requests);
        Assert.Contains("being tailored right now", Assert.Single(_telegram.Sent).Text);
    }

    [Fact]
    public async Task Content_without_a_cover_letter_sends_only_the_resume()
    {
        var jobId = await AddApprovedJobAsync();
        await TailorAsync(jobId, new FakeClaudeJsonClient(ClaudeResumeTailorTests.TailorReply, NoClaims));
        await using (var db = _db.Create())
        {
            var resume = await db.TailoredResumes.SingleAsync(r => r.JobPostingId == jobId);
            resume.Content = resume.Content with { CoverLetter = "" };
            resume.CoverLetterPdfPath = null;
            await db.SaveChangesAsync();
        }

        await FlushAsync();

        Assert.Contains("Kubernetes", Assert.Single(_telegram.Documents).Caption);
        Assert.NotNull((await LoadAsync(jobId)).Resume!.SentAt);
    }

    [Fact]
    public async Task Claims_on_the_first_try_only_regenerate_once_and_end_tailored()
    {
        var jobId = await AddApprovedJobAsync();
        var claude = new FakeClaudeJsonClient(ClaudeResumeTailorTests.TailorReply, OneClaim, ClaudeResumeTailorTests.TailorReply, NoClaims);

        await TailorAsync(jobId, claude);

        Assert.Equal(JobStatus.Tailored, (await LoadAsync(jobId)).Job.Status);
        var tailoring = claude.Requests.Where(r => r.SystemPrompt == TailoringPrompts.TailorSystem).ToList();
        Assert.Equal(2, tailoring.Count);
        Assert.Contains("led its team of four (stronger than the profile)", tailoring[1].UserMessage);
    }

    [Fact]
    public async Task Claims_on_both_tries_end_failed_with_the_claims_and_a_retry_message()
    {
        var jobId = await AddApprovedJobAsync();
        var claude = new FakeClaudeJsonClient(ClaudeResumeTailorTests.TailorReply, OneClaim, ClaudeResumeTailorTests.TailorReply, OneClaim);

        await TailorAsync(jobId, claude);

        var (job, resume) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.Contains("led its team of four", job.FailReason);
        Assert.False(resume!.Verified);
        Assert.Equal(["led its team of four (stronger than the profile)"], resume.UnsupportedClaims);

        await FlushAsync();

        var document = Assert.Single(_telegram.Documents);
        Assert.Contains("led its team of four", document.Caption);
        Assert.Equal([$"retry:{jobId}"], ButtonData(document.ReplyMarkup));
    }

    [Fact]
    public async Task Running_twice_tailors_once()
    {
        var jobId = await AddApprovedJobAsync();
        var claude = new FakeClaudeJsonClient(ClaudeResumeTailorTests.TailorReply, NoClaims);

        await TailorAsync(jobId, claude);
        await TailorAsync(jobId, claude);

        Assert.Equal(2, claude.Requests.Count);
        Assert.Equal(JobStatus.Tailored, (await LoadAsync(jobId)).Job.Status);
    }

    [Fact]
    public async Task The_sweep_queues_every_approved_job()
    {
        var jobId = await AddApprovedJobAsync();
        await using var db = _db.Create();

        await TailoringJobs.EnqueueApprovedAsync(db, _jobs, CancellationToken.None);

        var created = Assert.Single(_jobs.Created);
        Assert.Equal(nameof(TailoringJobs.TailorAsync), created.Method.Name);
        Assert.Equal(jobId, created.Args[0]);
    }
}
