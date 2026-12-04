using LeaveNow.Infrastructure.Notifications;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Tests.Persistence;

public sealed class TelegramPersistenceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task A_notice_round_trips()
    {
        await using (var db = _db.Create())
        {
            db.Notices.Add(Notice.ClaudeFailing("Rate limited", Now, new DateOnly(2026, 12, 4)));
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var saved = await fresh.Notices.SingleAsync();

        Assert.Contains("Last error: Rate limited", saved.Text);
        Assert.Equal(Now, saved.CreatedAt);
        Assert.Null(saved.SentAt);
        Assert.Equal("claude-failing:2026-12-04", saved.DedupeKey);
    }

    [Fact]
    public async Task A_dedupe_key_can_be_used_once()
    {
        await using var db = _db.Create();
        db.Notices.Add(Notice.ClaudeFailing("First", Now, new DateOnly(2026, 12, 4)));
        await db.SaveChangesAsync();

        db.Notices.Add(Notice.ClaudeFailing("Second", Now, new DateOnly(2026, 12, 4)));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Automatic_scans_start_unpaused_and_the_pause_round_trips()
    {
        await using (var db = _db.Create())
        {
            var schedule = await db.ScanSchedules.SingleAsync();
            Assert.False(schedule.Paused);
            schedule.Pause();
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();

        Assert.True((await fresh.ScanSchedules.SingleAsync()).Paused);
    }
}
