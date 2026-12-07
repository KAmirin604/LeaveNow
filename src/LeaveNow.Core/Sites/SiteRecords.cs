using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Sites;

public sealed record JobSummary(
    string ExternalId,
    string Title,
    string Company,
    string? Location,
    string Url,
    string? SalaryText,
    DateTimeOffset? PostedAt);

public sealed record SearchPage(IReadOnlyList<JobSummary> Jobs, bool HasNextPage);

/// <summary>What the listing page adds. A null field means the page didn't show it.</summary>
public sealed record JobDetails(string Description, ApplyType ApplyType, string? SalaryText = null, string? Location = null);
