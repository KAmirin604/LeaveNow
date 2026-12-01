using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Settings;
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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<JobPosting>(job =>
        {
            job.HasIndex(j => new { j.Source, j.ExternalId }).IsUnique();
            job.HasIndex(j => j.Status);
            job.Property(j => j.Source).HasConversion<string>();
            job.Property(j => j.Status).HasConversion<string>();
            job.Property(j => j.ApplyType).HasConversion<string>();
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
