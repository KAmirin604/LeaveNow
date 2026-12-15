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

        var profile = await ProfileAsync(cancellationToken);
        var resume = await db.TailoredResumes.SingleOrDefaultAsync(r => r.JobPostingId == jobId, cancellationToken);
        var (content, claims) = await WriteAsync(job, profile, resume?.Notes ?? [], cancellationToken);
        if (resume is null)
        {
            resume = new TailoredResume { JobPostingId = jobId, Content = content, PdfPath = PdfPath(storage.Value, jobId) };
            db.TailoredResumes.Add(resume);
        }

        await SaveAsync(resume, content, claims, profile, cancellationToken);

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

    /// <summary>Why a job's resume can't be changed now, or null when it can.</summary>
    public static string? WhyNotEnhance(JobPosting job, TailoredResume? resume) => (job.Status, resume) switch
    {
        (JobStatus.Approved, _) => $"Job {job.Id}'s resume is being tailored right now. Try again once it arrives.",
        (JobStatus.Applying, _) => $"LeaveNow is applying to job {job.Id} with its resume right now, so it can't change it.",
        (_, null) => $"Job {job.Id} has no tailored resume yet. Tap GO or Get resume on the job first.",
        _ => null,
    };

    public static void EnqueueEnhance(IBackgroundJobClient jobs, int jobId, string note) =>
        jobs.Enqueue<TailoringJobs>(tailoring => tailoring.EnhanceAsync(jobId, note, CancellationToken.None));

    /// <summary>
    /// Tailors the job's resume again, following <paramref name="note"/> on top of the notes before it, and sends the new PDF.
    /// The job's status doesn't change. If the new resume claims something the profile doesn't hold, even after one
    /// rewrite, the old resume stays and a notice says what was refused, since a note can't add a fact.
    /// </summary>
    [Queue("default")]
    [DisableConcurrentExecution(timeoutInSeconds: 1800)]
    [AutomaticRetry(Attempts = 1, DelaysInSeconds = new[] { 60 })]
    public async Task EnhanceAsync(int jobId, string note, CancellationToken cancellationToken)
    {
        var job = await db.Jobs.AsNoTracking().SingleOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        var resume = await db.TailoredResumes.SingleOrDefaultAsync(r => r.JobPostingId == jobId, cancellationToken);
        if (job is null)
        {
            return;
        }

        if (WhyNotEnhance(job, resume) is { } why)
        {
            db.Notices.Add(new Notice { Text = why, CreatedAt = clock.GetUtcNow() });
        }
        else
        {
            var profile = await ProfileAsync(cancellationToken);
            List<string> notes = [.. resume!.Notes, note.Trim()];
            var (content, claims) = await WriteAsync(job, profile, notes, cancellationToken);
            if (claims.Count > 0)
            {
                db.Notices.Add(new Notice { Text = Refused(job, claims), CreatedAt = clock.GetUtcNow() });
            }
            else
            {
                resume.Notes = notes;
                await SaveAsync(resume, content, claims, profile, cancellationToken);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        TelegramJobs.Enqueue(backgroundJobs);
    }

    public static string Refused(JobPosting job, IReadOnlyList<string> claims) =>
        $"""
        Couldn't change job {job.Id}'s resume ({job.Title} at {job.Company}): with your note, it claimed things your profile doesn't hold, even after one rewrite:
        {string.Join("\n", claims.Select(claim => $"- {claim}"))}

        The resume you have is unchanged. If they're true, add them to your profile in LeaveNow's web app, then reply again.
        """;

    private async Task<ProfileData> ProfileAsync(CancellationToken cancellationToken) =>
        (await db.Profiles.AsNoTracking().SingleOrDefaultAsync(cancellationToken))?.Data ?? new ProfileData();

    /// <summary>Writes and checks the content, rewriting it once if the check refuses a claim.</summary>
    private async Task<(TailoredContent Content, IReadOnlyList<string> Claims)> WriteAsync(
        JobPosting job, ProfileData profile, IReadOnlyList<string> notes, CancellationToken cancellationToken)
    {
        var full = await db.JobScores.AsNoTracking().SingleOrDefaultAsync(s => s.JobPostingId == job.Id && s.Stage == ScoreStage.Full, cancellationToken);
        var score = full is { Breakdown: { } breakdown }
            ? new FullScore(breakdown, full.TopMatches, [.. MissingSkills.StillMissing(full.MissingSkills, profile)], full.Model)
            : null;

        var content = await tailor.TailorAsync(job, profile, score, [], notes, cancellationToken);
        var claims = await tailor.VerifyAsync(content, profile, cancellationToken);
        if (claims.Count > 0)
        {
            content = await tailor.TailorAsync(job, profile, score, claims, notes, cancellationToken);
            claims = await tailor.VerifyAsync(content, profile, cancellationToken);
        }

        return (content, claims);
    }

    /// <summary>Renders the PDFs and puts the new content on the resume, ready to be sent again.</summary>
    private async Task SaveAsync(
        TailoredResume resume, TailoredContent content, IReadOnlyList<string> claims, ProfileData profile, CancellationToken cancellationToken)
    {
        var path = PdfPath(storage.Value, resume.JobPostingId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, renderer.Render(TailoredResumeBuilder.Build(content, profile)), cancellationToken);

        string? coverLetterPath = null;
        if (CoverLetter.From(content, profile.Contact) is { } letter)
        {
            coverLetterPath = CoverLetterPdfPath(storage.Value, resume.JobPostingId);
            await File.WriteAllBytesAsync(coverLetterPath, renderer.RenderCoverLetter(letter, Today(clock)), cancellationToken);
        }

        resume.Content = content;
        resume.PdfPath = path;
        resume.CoverLetterPdfPath = coverLetterPath;
        resume.Verified = claims.Count == 0;
        resume.UnsupportedClaims = [.. claims];
        resume.CreatedAt = clock.GetUtcNow();
        resume.SentAt = null;
    }
}
