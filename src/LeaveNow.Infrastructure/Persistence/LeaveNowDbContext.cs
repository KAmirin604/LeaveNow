using LeaveNow.Core.Applying;
using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Scoring;
using LeaveNow.Infrastructure.Tailoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace LeaveNow.Infrastructure.Persistence;

public class LeaveNowDbContext(DbContextOptions<LeaveNowDbContext> options) : DbContext(options)
{
    public DbSet<JobPosting> Jobs => Set<JobPosting>();
    public DbSet<UserProfile> Profiles => Set<UserProfile>();
    public DbSet<JobPreferences> Preferences => Set<JobPreferences>();
    public DbSet<SavedSearch> SavedSearches => Set<SavedSearch>();
    public DbSet<AnswerBankEntry> AnswerBank => Set<AnswerBankEntry>();
    public DbSet<SiteState> SiteStates => Set<SiteState>();
    public DbSet<ScanSchedule> ScanSchedules => Set<ScanSchedule>();
    public DbSet<JobScore> JobScores => Set<JobScore>();
    public DbSet<Notice> Notices => Set<Notice>();
    public DbSet<TailoredResume> TailoredResumes => Set<TailoredResume>();
    public DbSet<ApplicationAttempt> ApplicationAttempts => Set<ApplicationAttempt>();
    public DbSet<PendingQuestion> PendingQuestions => Set<PendingQuestion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<JobPosting>(job =>
        {
            job.HasIndex(j => new { j.Source, j.ExternalId }).IsUnique();
            job.HasIndex(j => j.Status);
            job.HasIndex(j => j.DiscoveredAt);
            job.HasIndex(j => new { j.DedupeKey, j.DiscoveredAt });
            job.Property(j => j.Source).HasConversion<string>();
            job.Property(j => j.Status).HasConversion<string>();
            job.Property(j => j.ApplyType).HasConversion<string>();
            job.Property(j => j.RetryTo).HasConversion<string>();
            job.HasOne<SavedSearch>().WithMany().HasForeignKey(j => j.SavedSearchId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<UserProfile>(profile =>
        {
            profile.Property(p => p.Id).ValueGeneratedNever();
            profile.Property(p => p.Data).HasConversion(ProfileDataJson.Converter, ProfileDataJson.Comparer).HasColumnType("jsonb");
        });

        modelBuilder.Entity<JobPreferences>(preferences =>
        {
            preferences.Property(p => p.Id).ValueGeneratedNever();
        });

        modelBuilder.Entity<AnswerBankEntry>(answer =>
        {
            answer.HasIndex(a => a.NormalizedQuestion).IsUnique();
            answer.Property(a => a.Source).HasConversion<string>();
        });

        modelBuilder.Entity<SiteState>(site =>
        {
            site.HasKey(s => s.Site);
            site.Property(s => s.Site).HasConversion<string>();
            site.Property(s => s.PauseReason).HasConversion<string>();
            site.HasData(new SiteState { Site = JobSource.LinkedIn }, new SiteState { Site = JobSource.JobStreet });
        });

        modelBuilder.Entity<ScanSchedule>(schedule =>
        {
            schedule.Property(s => s.Id).ValueGeneratedNever();
            schedule.HasData(new ScanSchedule());
        });

        modelBuilder.Entity<JobScore>(score =>
        {
            // A job is scored once per stage, so a retried or repeated scoring job can't add a second row.
            score.HasIndex(s => new { s.JobPostingId, s.Stage }).IsUnique();
            score.Property(s => s.Stage).HasConversion<string>();
            score.Property(s => s.Breakdown).HasConversion(ScoreBreakdownJson.Converter).HasColumnType("jsonb");
            score.HasOne<JobPosting>().WithMany().HasForeignKey(s => s.JobPostingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TailoredResume>(resume =>
        {
            // One per job: a new tailoring run replaces the row instead of adding a version (design §5).
            resume.HasIndex(r => r.JobPostingId).IsUnique();
            resume.Property(r => r.Content).HasConversion(TailoredContentJson.Converter, TailoredContentJson.Comparer).HasColumnType("jsonb");
            resume.HasOne<JobPosting>().WithMany().HasForeignKey(r => r.JobPostingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Notice>(notice =>
        {
            notice.HasIndex(n => n.DedupeKey).IsUnique();
            notice.HasIndex(n => n.SentAt);
        });

        modelBuilder.Entity<ApplicationAttempt>(attempt =>
        {
            attempt.HasIndex(a => new { a.JobPostingId, a.StartedAt });
            attempt.HasIndex(a => a.StartedAt);
            attempt.Property(a => a.Outcome).HasConversion<string>();
            attempt.HasOne<JobPosting>().WithMany().HasForeignKey(a => a.JobPostingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PendingQuestion>(question =>
        {
            question.HasIndex(q => q.JobPostingId);
            question.HasIndex(q => q.TelegramMessageId);
            question.Property(q => q.Kind).HasConversion<string>();
            question.HasOne<JobPosting>().WithMany().HasForeignKey(q => q.JobPostingId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Npgsql refuses non-UTC offsets for timestamptz, so normalize here instead of trusting every caller.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>();
    }

    private sealed class UtcDateTimeOffsetConverter() : ValueConverter<DateTimeOffset, DateTimeOffset>(
        value => value.ToUniversalTime(),
        value => value);
}
