using LeaveNow.Api.Security;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Validation;
using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Infrastructure.Resumes;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Api.Endpoints;

public static class ProfileEndpoints
{
    public const long MaxResumeBytes = 5 * 1024 * 1024;

    /// <param name="Added">What an upload added to the profile; empty for anything else.</param>
    public sealed record ProfileResponse(ProfileData Data, bool HasResume, DateTimeOffset UpdatedAt, IReadOnlyList<string> Added);

    public static RouteGroupBuilder MapProfileEndpoints(this RouteGroupBuilder api)
    {
        var profile = api.MapGroup("/profile");
        profile.MapGet("", Get);
        profile.MapPut("", Put);
        profile.MapDelete("", Clear);
        profile.MapPost("/resume", UploadResume).DisableAntiforgeryBehindAppHeader();
        return api;
    }

    private static async Task<IResult> Get(LeaveNowDbContext db, CancellationToken cancellationToken) =>
        await db.Profiles.FindAsync([UserProfile.SingletonId], cancellationToken) is { } profile
            ? Results.Ok(ToResponse(profile))
            : Results.NotFound();

    private static async Task<IResult> Clear(LeaveNowDbContext db, CancellationToken cancellationToken)
    {
        // A missing profile also prevents capture from running without redaction details.
        await db.Profiles.Where(p => p.Id == UserProfile.SingletonId).ExecuteDeleteAsync(cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> Put(ProfileData data, LeaveNowDbContext db, ResumeFileStore store, TimeProvider clock, CancellationToken cancellationToken)
    {
        var errors = data.Validate();
        if (!errors.IsValid)
        {
            return Results.ValidationProblem(errors);
        }

        var profile = await GetOrAddAsync(db, cancellationToken);
        profile.Data = data;
        profile.OriginalResumePath ??= store.ExistingOriginalPath;
        profile.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(ToResponse(profile));
    }

    private static async Task<IResult> UploadResume(
        IFormFile file,
        IResumeParser parser,
        ResumeFileStore store,
        LeaveNowDbContext db,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (!file.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return Results.ValidationProblem(new ValidationErrors { { "file", "Only PDF files are supported." } });
        }
        if (file.Length is 0 or > MaxResumeBytes)
        {
            return Results.ValidationProblem(new ValidationErrors { { "file", "Upload a PDF up to 5 MB." } });
        }

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        var pdf = buffer.ToArray();

        ProfileData parsed;
        try
        {
            parsed = await parser.ParseAsync(pdf, cancellationToken);
        }
        catch (ResumeParseException ex)
        {
            return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "Couldn't read that resume.", detail: ex.Message);
        }

        var profile = await GetOrAddAsync(db, cancellationToken);
        var merge = ProfileMerge.Merge(profile.Data, parsed);
        profile.Data = merge.Profile;
        profile.OriginalResumePath = await store.SaveOriginalAsync(pdf, cancellationToken);
        profile.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(ToResponse(profile, merge.Added));
    }

    private static async Task<UserProfile> GetOrAddAsync(LeaveNowDbContext db, CancellationToken cancellationToken)
    {
        if (await db.Profiles.FindAsync([UserProfile.SingletonId], cancellationToken) is { } existing)
        {
            return existing;
        }
        var created = new UserProfile();
        db.Profiles.Add(created);
        return created;
    }

    private static ProfileResponse ToResponse(UserProfile profile, IReadOnlyList<string>? added = null) =>
        new(profile.Data, profile.OriginalResumePath is not null, profile.UpdatedAt, added ?? []);
}
