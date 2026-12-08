using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Tailoring;
using LeaveNow.Infrastructure.Applying;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Infrastructure.Scoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Tailoring;

public sealed class TailoringJobs(
    LeaveNowDbContext db,
    IResumeTailor tailor,
    IResumeRenderer renderer,
    IBackgroundJobClient backgroundJobs,
    TimeProvider clock,
    IOptions<StorageOptions> storage)
{
    public static void Enqueue(IBackgroundJobClient jobs, int jobId) =>
        jobs.Enqueue<TailoringJobs>(tailoring => tailoring.TailorAsync(jobId, CancellationToken.None));

    public static async Task EnqueueApprovedAsync(LeaveNowDbContext db, IBackgroundJobClient jobs, CancellationToken cancellationToken)
    {
        var approved = await db.Jobs.Where(j => j.Status == JobStatus.Approved).OrderBy(j => j.Id).Select(j => j.Id).ToListAsync(cancellationToken);
        foreach (var jobId in approved)
        {
            Enqueue(jobs, jobId);
        }
    }

    public static string PdfPath(StorageOptions storage, int jobId) =>
        Path.GetFullPath(Path.Combine(storage.DataDirectory, "resumes", $"{jobId}.pdf"));

    public static string CoverLetterPdfPath(StorageOptions storage, int jobId) =>
        Path.GetFullPath(Path.Combine(storage.DataDirectory, "resumes", $"{jobId}-cover-letter.pdf"));

    /// <summary>The day a cover letter written now is dated, in the user's time zone.</summary>
    public static DateOnly Today(TimeProvider clock) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), clock.LocalTimeZone).DateTime);

    [Queue("default")]
    [DisableConcurrentExecution(timeoutInSeconds: 1800)]
    [AutomaticRetry(Attempts = 3, DelaysInSeconds = new[] { 60, 300, 900 })]
    public async Task TailorAsync(int jobId, CancellationToken cancellationToken)
    {
        var job = await db.Jobs.SingleOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job is not { Status: JobStatus.Approved })
        {
            return;
        }

        var profile = (await db.Profiles.AsNoTracking().SingleOrDefaultAsync(cancellationToken))?.Data ?? new ProfileData();
        var full = await db.JobScores.AsNoTracking().SingleOrDefaultAsync(s => s.JobPostingId == jobId && s.Stage == ScoreStage.Full, cancellationToken);
        var score = full is { Breakdown: { } breakdown } ? new FullScore(breakdown, full.TopMatches, full.MissingSkills, full.Model) : null;

        var content = await tailor.TailorAsync(job, profile, score, [], cancellationToken);
        var claims = await tailor.VerifyAsync(content, profile, cancellationToken);
        if (claims.Count > 0)
        {
            content = await tailor.TailorAsync(job, profile, score, claims, cancellationToken);
            claims = await tailor.VerifyAsync(content, profile, cancellationToken);
        }

        var path = PdfPath(storage.Value, jobId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, renderer.Render(TailoredResumeBuilder.Build(content, profile)), cancellationToken);

        string? coverLetterPath = null;
        if (CoverLetter.From(content, profile.Contact) is { } letter)
        {
            coverLetterPath = CoverLetterPdfPath(storage.Value, jobId);
            await File.WriteAllBytesAsync(coverLetterPath, renderer.RenderCoverLetter(letter, Today(clock)), cancellationToken);
        }

        var resume = await db.TailoredResumes.SingleOrDefaultAsync(r => r.JobPostingId == jobId, cancellationToken);
        if (resume is null)
        {
            resume = new TailoredResume { JobPostingId = jobId, Content = content, PdfPath = path };
            db.TailoredResumes.Add(resume);
        }

        resume.Content = content;
        resume.PdfPath = path;
        resume.CoverLetterPdfPath = coverLetterPath;
        resume.Verified = claims.Count == 0;
        resume.UnsupportedClaims = [.. claims];
        resume.CreatedAt = clock.GetUtcNow();
        resume.SentAt = null;

        if (claims.Count == 0)
        {
            job.MoveTo(JobStatus.Tailored);
        }
        else
        {
            job.Fail($"Your profile doesn't support these claims, even after one rewrite: {string.Join("; ", claims)}");
        }

        await db.SaveChangesAsync(cancellationToken);
        TelegramJobs.Enqueue(backgroundJobs);
        ApplyJobs.Enqueue(backgroundJobs);
    }
}
