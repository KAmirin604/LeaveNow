using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Tests;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Tests;

/// <summary>A fresh Postgres database with all migrations applied. Dropped when disposed.</summary>
public sealed class TestDb : IDisposable
{
    private readonly string _connectionString = TestPostgres.CreateDatabase();

    public TestDb()
    {
        using var db = Create();
        db.Database.Migrate();
    }

    /// <summary>A fresh context (empty change tracker) over the same database.</summary>
    public LeaveNowDbContext Create() =>
        new(new DbContextOptionsBuilder<LeaveNowDbContext>().UseNpgsql(_connectionString).Options);

    public void Dispose() => TestPostgres.DropDatabase(_connectionString);
}
