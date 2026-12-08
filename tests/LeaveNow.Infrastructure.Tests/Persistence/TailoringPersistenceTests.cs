using LeaveNow.Core.Jobs;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Screening;
using LeaveNow.Core.Tailoring;
using LeaveNow.Infrastructure.Tailoring;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Tests.Persistence;

public sealed class TailoringPersistenceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private static JobPosting ApprovedJob()
    {
        var job = new JobPosting { ExternalId = "li-1", Title = "Backend Developer", Company = "Acme", Url = "https://jobs.example/1" };
        job.ApplyScreening(ScreeningResult.Pass);
        job.ApplyScoring(new ScoringDecision(JobStatus.BelowThreshold, 60));
        job.MoveTo(JobStatus.Approved);
        return job;
    }

    [Fact]
    public async Task A_tailored_resume_and_a_fail_reason_round_trip()
    {
        var content = new TailoredContent(
            "Backend engineer.",
            ["C#", "PostgreSQL"],
            [new TailoredRole(0, [new TailoredBullet("Built a payments API", [0, 1])])],
            [new TailoredProject(0, "A job hunting app")],
            [1],
            []);
        int jobId;
        await using (var db = _db.Create())
        {
            var job = ApprovedJob();
            job.Fail("Unsupported: led a team of ten");
            db.Jobs.Add(job);
            await db.SaveChangesAsync();
            jobId = job.Id;
            db.TailoredResumes.Add(new TailoredResume
            {
                JobPostingId = jobId,
                Content = content,
                PdfPath = @"C:\data\resumes\1.pdf",
                Verified = false,
                UnsupportedClaims = ["led a team of ten"],
                CreatedAt = Now,
            });
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var savedJob = await fresh.Jobs.SingleAsync();
        var saved = await fresh.TailoredResumes.SingleAsync();

        Assert.Equal(JobStatus.Failed, savedJob.Status);
        Assert.Equal("Unsupported: led a team of ten", savedJob.FailReason);
        Assert.Equal(jobId, saved.JobPostingId);
        Assert.Equal("Backend engineer.", saved.Content.Summary);
        Assert.Equal(["C#", "PostgreSQL"], saved.Content.Skills);
        Assert.Equal([0, 1], saved.Content.Roles.Single().Bullets.Single().Sources);
        Assert.Equal([1], saved.Content.Certifications);
        Assert.Equal(["led a team of ten"], saved.UnsupportedClaims);
        Assert.False(saved.Verified);
        Assert.Null(saved.SentAt);
        Assert.Equal(Now, saved.CreatedAt);
    }

    [Fact]
    public async Task A_row_saved_before_cover_letters_reads_with_none()
    {
        await using (var db = _db.Create())
        {
            var job = ApprovedJob();
            db.Jobs.Add(job);
            await db.SaveChangesAsync();
            db.TailoredResumes.Add(new TailoredResume
            {
                JobPostingId = job.Id,
                Content = new TailoredContent("Backend engineer.", [], [], [], [], [], "A letter."),
                PdfPath = "a.pdf",
                CreatedAt = Now,
            });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("""UPDATE "TailoredResumes" SET "Content" = "Content" - 'coverLetter'""");
        }

        await using var fresh = _db.Create();
        var saved = await fresh.TailoredResumes.SingleAsync();

        Assert.Equal("Backend engineer.", saved.Content.Summary);
        Assert.Equal("", saved.Content.CoverLetter);
        Assert.Null(saved.CoverLetterPdfPath);
        Assert.Null(CoverLetter.From(saved.Content, new()));
    }

    [Fact]
    public async Task A_job_has_at_most_one_tailored_resume()
    {
        await using var db = _db.Create();
        var job = ApprovedJob();
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        var content = new TailoredContent("", [], [], [], [], []);
        db.TailoredResumes.Add(new TailoredResume { JobPostingId = job.Id, Content = content, PdfPath = "a.pdf", CreatedAt = Now });
        db.TailoredResumes.Add(new TailoredResume { JobPostingId = job.Id, Content = content, PdfPath = "b.pdf", CreatedAt = Now });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
