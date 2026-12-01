using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;
using LeaveNow.Core.Validation;
using LeaveNow.Infrastructure.Capture;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Api.Endpoints;

/// <summary>Development only: saves real site pages for writing the site adapters (README "Capturing pages for the site adapters").</summary>
public static class CaptureEndpoints
{
    public sealed record CaptureRequest(JobSource Site, CaptureKind Kind, string Url);

    public static RouteGroupBuilder MapCaptureEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/dev/captures", Capture);
        return api;
    }

    private static async Task<IResult> Capture(CaptureRequest request, LeaveNowDbContext db, IBackgroundJobClient jobs, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var url) || !JobSites.IsOnSite(request.Site, url))
        {
            errors.Add("url", $"Use an https link on the {request.Site} website.");
        }

        if (!await db.Profiles.AnyAsync(cancellationToken))
        {
            errors.Add("profile", "Save your profile first: capturing removes your name, email and phone using it.");
        }

        if (!errors.IsValid)
        {
            return Results.ValidationProblem(errors);
        }

        var address = url!.ToString();
        jobs.Enqueue<CaptureJobs>(capture => capture.CaptureAsync(request.Site, request.Kind, address, CancellationToken.None));
        return Results.Accepted();
    }
}
