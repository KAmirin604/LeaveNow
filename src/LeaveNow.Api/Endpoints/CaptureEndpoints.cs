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
    public static readonly TimeSpan CaptureTimeout = TimeSpan.FromSeconds(60);

    public sealed record CaptureRequest(JobSource Site, CaptureKind Kind, string Url);

    public sealed record WalkRequest(JobSource Site, string Url);

    /// <param name="File">The scrubbed copy's file name, never its contents.</param>
    public sealed record CapturedStep(string File);

    public static RouteGroupBuilder MapCaptureEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/dev/captures", Capture);
        api.MapPost("/dev/captures/walk", Walk);
        api.MapPost("/dev/captures/current", CaptureCurrent);
        return api;
    }

    private static async Task<IResult> Capture(CaptureRequest request, LeaveNowDbContext db, IBackgroundJobClient jobs, CancellationToken cancellationToken)
    {
        var errors = await ValidateAsync(request.Site, request.Url, db, cancellationToken);
        if (!errors.IsValid)
        {
            return Results.ValidationProblem(errors);
        }

        var address = new Uri(request.Url).ToString();
        jobs.Enqueue<CaptureJobs>(capture => capture.CaptureAsync(request.Site, request.Kind, address, CancellationToken.None));
        return Results.Accepted();
    }

    /// <summary>Opens a job's page in LeaveNow's Chrome for the user to walk its apply form by hand (milestone 6 decision 9).</summary>
    private static async Task<IResult> Walk(WalkRequest request, LeaveNowDbContext db, IBackgroundJobClient jobs, CancellationToken cancellationToken)
    {
        var errors = await ValidateAsync(request.Site, request.Url, db, cancellationToken);
        if (!errors.IsValid)
        {
            return Results.ValidationProblem(errors);
        }

        var address = new Uri(request.Url).ToString();
        jobs.Enqueue<CaptureJobs>(capture => capture.WalkFormAsync(request.Site, address, CancellationToken.None));
        return Results.Accepted();
    }

    private static async Task<IResult> CaptureCurrent(FormWalk walk, CancellationToken cancellationToken)
    {
        try
        {
            return await walk.RequestCaptureAsync(CaptureTimeout, cancellationToken) is { } files
                ? Results.Ok(new CapturedStep(Path.GetFileName(files.ScrubbedHtml)))
                : Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "No job page is open.",
                    detail: "Click Open job page first, and keep its window open while you capture.");
        }
        catch (CaptureScrubException exception)
        {
            return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "This step wasn't saved scrubbed.", detail: exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            return Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "This step wasn't captured.", detail: exception.Message);
        }
        catch (TimeoutException)
        {
            return Results.Problem(statusCode: StatusCodes.Status504GatewayTimeout, title: "Capturing the page took too long.");
        }
    }

    private static async Task<ValidationErrors> ValidateAsync(JobSource site, string url, LeaveNowDbContext db, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || !JobSites.IsOnSite(site, address))
        {
            errors.Add("url", $"Use an https link on the {site} website.");
        }

        if (!await db.Profiles.AnyAsync(cancellationToken))
        {
            errors.Add("profile", "Save your profile first: capturing removes your name, email and phone using it.");
        }

        return errors;
    }
}
