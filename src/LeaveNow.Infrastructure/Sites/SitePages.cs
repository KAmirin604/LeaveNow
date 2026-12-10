using AngleSharp.Dom;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;

namespace LeaveNow.Infrastructure.Sites;

public static class SitePages
{
    private static readonly string[] CaptchaElements =
        ["iframe[src*='captcha' i]", "iframe[src*='challenges.cloudflare.com' i]", "iframe[title*='captcha' i]", "[id*='captcha' i]"];

    private static readonly string[] CaptchaTitles = ["just a moment", "security verification", "security check", "access denied"];

    public static bool LooksLikeCaptcha(IDocument document) =>
        CaptchaElements.Any(selector => document.QuerySelector(selector) is not null)
        || CaptchaTitles.Any(title => document.Title?.Contains(title, StringComparison.OrdinalIgnoreCase) == true);

    /// <summary>The CAPTCHA or login page the site's own pages would stop on, or null for any other page.</summary>
    public static SiteProblem? BlockedBy(JobSource site, string html, Uri url)
    {
        var document = HtmlText.Parse(html);
        try
        {
            switch (site)
            {
                case JobSource.LinkedIn:
                    LinkedInPages.ThrowIfBlocked(document, url);
                    break;
                case JobSource.JobStreet:
                    JobStreetPages.ThrowIfBlocked(document, url);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(site), site, "No pages for this site.");
            }

            return null;
        }
        catch (SiteProblemException blocked)
        {
            return blocked.Problem;
        }
    }

    public static SiteProblemException Captcha(string site, Uri url) =>
        new(SiteProblem.Captcha, $"{site} showed a CAPTCHA or security check at {url}.");

    public static SiteProblemException LoggedOut(string site, Uri url) =>
        new(SiteProblem.LoggedOut, $"{site} showed its login page at {url}.");

    public static SiteProblemException Unexpected(string site, string what, Uri url) =>
        new(SiteProblem.PageFailed, $"{site} page at {url} has no {what}; the layout may have changed.");

    /// <summary>The address as a URI if it is https on the site's own domain; otherwise a failed page, before anything is loaded.</summary>
    public static Uri OnSite(JobSource site, string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && JobSites.IsOnSite(site, uri)
            ? uri
            : throw new SiteProblemException(SiteProblem.PageFailed, $"{url} is not a {JobSites.All[site].DisplayName} address.");
}
