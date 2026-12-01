using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Sites;

public sealed record JobSiteInfo(string DisplayName, Uri LoginUrl, string Domain);

/// <summary>Fixed facts about each supported site.</summary>
public static class JobSites
{
    public static readonly IReadOnlyDictionary<JobSource, JobSiteInfo> All = new Dictionary<JobSource, JobSiteInfo>
    {
        [JobSource.LinkedIn] = new("LinkedIn", new Uri("https://www.linkedin.com/login"), "linkedin.com"),
        // JobStreet Malaysia has no stable direct login URL; the user clicks Sign in on the home page.
        [JobSource.JobStreet] = new("JobStreet", new Uri("https://my.jobstreet.com/"), "jobstreet.com"),
    };

    /// <summary>True for an https address on the site's own domain or one of its subdomains.</summary>
    public static bool IsOnSite(JobSource site, Uri url) =>
        All.TryGetValue(site, out var info)
        && url.Scheme == Uri.UriSchemeHttps
        && (url.Host == info.Domain || url.Host.EndsWith("." + info.Domain, StringComparison.OrdinalIgnoreCase));
}
