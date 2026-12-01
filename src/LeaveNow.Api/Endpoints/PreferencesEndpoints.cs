using LeaveNow.Core.Settings;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Api.Endpoints;

public static class PreferencesEndpoints
{
    public static RouteGroupBuilder MapPreferencesEndpoints(this RouteGroupBuilder api)
    {
        var preferences = api.MapGroup("/preferences");
        preferences.MapGet("", Get);
        preferences.MapPut("", Put);
        return api;
    }

    private static async Task<IResult> Get(LeaveNowDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await db.Preferences.AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? new JobPreferences());

    private static async Task<IResult> Put(JobPreferences preferences, LeaveNowDbContext db, CancellationToken cancellationToken)
    {
        preferences.Id = JobPreferences.SingletonId;
        preferences.Normalize();
        var errors = preferences.Validate();
        if (!errors.IsValid)
        {
            return Results.ValidationProblem(errors);
        }

        if (await db.Preferences.AnyAsync(cancellationToken))
        {
            db.Preferences.Update(preferences);
        }
        else
        {
            db.Preferences.Add(preferences);
        }
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(preferences);
    }
}
