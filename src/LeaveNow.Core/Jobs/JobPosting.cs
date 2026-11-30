namespace LeaveNow.Core.Jobs;

public class JobPosting
{
    public int Id { get; set; }
    public JobSource Source { get; set; }
    /// <summary>The site's own job ID. Unique together with <see cref="Source"/>.</summary>
    public required string ExternalId { get; set; }
    public required string Title { get; set; }
    public required string Company { get; set; }
    public string? Location { get; set; }
    public required string Url { get; set; }
    public string Description { get; set; } = "";
    public ApplyType ApplyType { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Discovered;
    public int? Score { get; set; }
    public DateTimeOffset DiscoveredAt { get; set; }
}
