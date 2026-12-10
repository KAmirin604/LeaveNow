using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Sites;

/// <param name="HomeUrl">A logged-in page that shows the site's CAPTCHA, if it has one up, for the user to solve.</param>
public sealed record JobSiteInfo(string DisplayName, Uri LoginUrl, Uri HomeUrl, string Domain);

public static class JobSites
{
    public static readonly IReadOnlyDictionary<JobSource, JobSiteInfo> All = new Dictionary<JobSource, JobSiteInfo>
    {
        [JobSource.LinkedIn] = new("LinkedIn", new Uri("https://www.linkedin.com/login"), new Uri("https://www.linkedin.com/jobs/"), "linkedin.com"),
        // JobStreet Malaysia has no stable direct login URL; the user clicks Sign in on the home page.
        [JobSource.JobStreet] = new("JobStreet", new Uri("https://my.jobstreet.com/"), new Uri("https://my.jobstreet.com/"), "jobstreet.com"),
    };

    /// <summary>True for an https address on the site's own domain or one of its subdomains.</summary>
    public static bool IsOnSite(JobSource site, Uri url) =>
        All.TryGetValue(site, out var info)
        && url.Scheme == Uri.UriSchemeHttps
        && (url.Host == info.Domain || url.Host.EndsWith("." + info.Domain, StringComparison.OrdinalIgnoreCase));
}
