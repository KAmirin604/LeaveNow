using LeaveNow.Core.Jobs;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Tests.Persistence;

public sealed class LeaveNowDbContextTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public LeaveNowDbContextTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    private LeaveNowDbContext CreateContext()
    {
        var context = new LeaveNowDbContext(
            new DbContextOptionsBuilder<LeaveNowDbContext>().UseSqlite(_connection).Options);
        context.Database.Migrate();
        return context;
    }

    private static JobPosting Job(JobSource source, string externalId) => new()
    {
        Source = source,
        ExternalId = externalId,
        Title = "Software Engineer",
        Company = "Acme",
        Url = $"https://example.com/{externalId}",
        DiscoveredAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Rejects_the_same_job_twice_from_the_same_site()
    {
        await using var db = CreateContext();
        db.Jobs.Add(Job(JobSource.LinkedIn, "123"));
        await db.SaveChangesAsync();

        db.Jobs.Add(Job(JobSource.LinkedIn, "123"));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Allows_the_same_external_id_on_different_sites()
    {
        await using var db = CreateContext();
        db.Jobs.AddRange(Job(JobSource.LinkedIn, "123"), Job(JobSource.JobStreet, "123"));

        await db.SaveChangesAsync();

        Assert.Equal(2, await db.Jobs.CountAsync());
    }

    [Fact]
    public async Task Round_trips_status_and_discovered_at()
    {
        var discoveredAt = new DateTimeOffset(2026, 11, 30, 9, 15, 0, TimeSpan.FromHours(8));
        await using (var db = CreateContext())
        {
            var job = Job(JobSource.JobStreet, "abc");
            job.Status = JobStatus.Scored;
            job.DiscoveredAt = discoveredAt;
            db.Jobs.Add(job);
            await db.SaveChangesAsync();
        }

        await using var fresh = CreateContext();
        var saved = await fresh.Jobs.SingleAsync();

        Assert.Equal(JobStatus.Scored, saved.Status);
        Assert.Equal(discoveredAt, saved.DiscoveredAt);
    }
}
