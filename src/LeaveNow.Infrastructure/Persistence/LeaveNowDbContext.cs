using LeaveNow.Core.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace LeaveNow.Infrastructure.Persistence;

public class LeaveNowDbContext(DbContextOptions<LeaveNowDbContext> options) : DbContext(options)
{
    public DbSet<JobPosting> Jobs => Set<JobPosting>();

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
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite has no native DateTimeOffset type; store as a number so ordering and filtering work in SQL.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
    }
}
