using Hangfire.States;
using Hangfire.Storage;
using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Infrastructure.Scoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace LeaveNow.Infrastructure.Notifications;

/// <summary>
/// Design §7: when a scoring job fails for good, add the "Claude is failing" notice, at most one per local day.
/// Hangfire applies the Failed state only once the retries are used up, so a retry alone never warns.
/// </summary>
public sealed class ScoringFailureFilter(IServiceScopeFactory scopes, ILogger<ScoringFailureFilter> logger) : IApplyStateFilter
{
    public void OnStateApplied(ApplyStateContext context, IWriteOnlyTransaction transaction)
    {
        if (!IsFinalScoringFailure(context.BackgroundJob.Job?.Type, context.NewState, out var error))
        {
            return;
        }

        try
        {
            using var scope = scopes.CreateScope();
            var services = scope.ServiceProvider;
            AddClaudeWarningAsync(
                    services.GetRequiredService<LeaveNowDbContext>(),
                    error,
                    services.GetRequiredService<TimeProvider>(),
                    CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception exception)
        {
            // An exception here would break Hangfire's state change, and the warning isn't worth that.
            logger.LogWarning(exception, "Couldn't add the Claude warning notice");
        }
    }

    public void OnStateUnapplied(ApplyStateContext context, IWriteOnlyTransaction transaction)
    {
    }

    public static bool IsFinalScoringFailure(Type? jobType, IState newState, out string error)
    {
        error = newState is FailedState failed ? failed.Exception.Message : "";
        return jobType == typeof(ScoringJobs) && newState is FailedState;
    }

    /// <summary>Adds today's warning unless it exists. Returns whether it added one.</summary>
    public static async Task<bool> AddClaudeWarningAsync(LeaveNowDbContext db, string error, TimeProvider clock, CancellationToken cancellationToken)
    {
        var day = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var key = Notice.ClaudeFailingKey(day);
        if (await db.Notices.AnyAsync(notice => notice.DedupeKey == key, cancellationToken))
        {
            return false;
        }

        db.Notices.Add(Notice.ClaudeFailing(error, clock.GetUtcNow(), day));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }
}
