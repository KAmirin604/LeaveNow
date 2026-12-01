using LeaveNow.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Tests;

/// <summary>An in-memory SQLite database with all migrations applied. Lives until disposed.</summary>
public sealed class TestDb : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public TestDb()
    {
        _connection.Open();
        using var db = Create();
        db.Database.Migrate();
    }

    /// <summary>A fresh context (empty change tracker) over the same database.</summary>
    public LeaveNowDbContext Create() =>
        new(new DbContextOptionsBuilder<LeaveNowDbContext>().UseSqlite(_connection).Options);

    public void Dispose() => _connection.Dispose();
}
