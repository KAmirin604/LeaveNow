using LeaveNow.Core.Jobs;
using LeaveNow.Core.Validation;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Api.Endpoints;

public static class JobEndpoints
{
    public const int PageSize = 200;

    public sealed record JobListItem(
        int Id,
        JobSource Source,
        string Title,
        string Company,
        string? Location,
        string? SalaryText,
        DateTimeOffset? PostedAt,
        DateTimeOffset DiscoveredAt,
        JobStatus Status,
        string? RejectReason,
        string Url);

    public static RouteGroupBuilder MapJobEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/jobs", List);
        return api;
    }

    private static async Task<IResult> List(string? status, LeaveNowDbContext db, CancellationToken cancellationToken)
    {
        var jobs = db.Jobs.AsNoTracking();
        if (!string.IsNullOrEmpty(status))
        {
            if (!Enum.TryParse<JobStatus>(status, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
            {
                return Results.ValidationProblem(new ValidationErrors { { "status", $"Unknown status '{status}'." } });
            }

            jobs = jobs.Where(job => job.Status == parsed);
        }

        return Results.Ok(await jobs
            .OrderByDescending(job => job.DiscoveredAt)
            .ThenByDescending(job => job.Id)
            .Take(PageSize)
            .Select(job => new JobListItem(
                job.Id, job.Source, job.Title, job.Company, job.Location, job.SalaryText, job.PostedAt,
                job.DiscoveredAt, job.Status, job.RejectReason, job.Url))
            .ToListAsync(cancellationToken));
    }
}
