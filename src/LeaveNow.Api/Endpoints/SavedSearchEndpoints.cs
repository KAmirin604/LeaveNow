using LeaveNow.Core.Settings;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Api.Endpoints;

public static class SavedSearchEndpoints
{
    public sealed record SavedSearchRequest(string Keywords, string Location, bool IncludeLinkedIn, bool IncludeJobStreet, bool Enabled)
    {
        public void ApplyTo(SavedSearch search)
        {
            search.Keywords = Keywords;
            search.Location = Location;
            search.IncludeLinkedIn = IncludeLinkedIn;
            search.IncludeJobStreet = IncludeJobStreet;
            search.Enabled = Enabled;
            search.Normalize();
        }
    }

    public static RouteGroupBuilder MapSavedSearchEndpoints(this RouteGroupBuilder api)
    {
        var searches = api.MapGroup("/searches");
        searches.MapGet("", List);
        searches.MapPost("", Create);
        searches.MapPut("/{id:int}", Update);
        searches.MapDelete("/{id:int}", Delete);
        return api;
    }

    private static async Task<IResult> List(LeaveNowDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await db.SavedSearches.AsNoTracking().OrderBy(s => s.Id).ToListAsync(cancellationToken));

    private static async Task<IResult> Create(SavedSearchRequest request, LeaveNowDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var search = new SavedSearch { CreatedAt = clock.GetUtcNow() };
        request.ApplyTo(search);
        var errors = search.Validate();
        if (!errors.IsValid)
        {
            return Results.ValidationProblem(errors);
        }

        db.SavedSearches.Add(search);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Created($"/api/searches/{search.Id}", search);
    }

    private static async Task<IResult> Update(int id, SavedSearchRequest request, LeaveNowDbContext db, CancellationToken cancellationToken)
    {
        if (await db.SavedSearches.FindAsync([id], cancellationToken) is not { } search)
        {
            return Results.NotFound();
        }

        request.ApplyTo(search);
        var errors = search.Validate();
        if (!errors.IsValid)
        {
            return Results.ValidationProblem(errors);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(search);
    }

    private static async Task<IResult> Delete(int id, LeaveNowDbContext db, CancellationToken cancellationToken) =>
        await db.SavedSearches.Where(s => s.Id == id).ExecuteDeleteAsync(cancellationToken) == 0
            ? Results.NotFound()
            : Results.NoContent();
}
