using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Tests;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Tests;

public sealed class TestDb : IDisposable
{
    public string ConnectionString { get; } = TestPostgres.CreateDatabase();

    public TestDb()
    {
        using var db = Create();
        db.Database.Migrate();
    }

    public LeaveNowDbContext Create() =>
        new(new DbContextOptionsBuilder<LeaveNowDbContext>().UseNpgsql(ConnectionString).Options);

    public void Dispose() => TestPostgres.DropDatabase(ConnectionString);
}
