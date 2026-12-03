using AngleSharp.Dom;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>
/// What both sites' page readers share: signs that a page is a CAPTCHA or bot check, the on-site address check, and
/// the problems they report. No blocked page has been captured yet, so the CAPTCHA signs are assumed.
/// </summary>
public static class SitePages
{
    private static readonly string[] CaptchaElements =
        ["iframe[src*='captcha' i]", "iframe[src*='challenges.cloudflare.com' i]", "iframe[title*='captcha' i]", "[id*='captcha' i]"];

    // Page text is not searched for "unusual activity": a job description can contain it.
    private static readonly string[] CaptchaTitles = ["just a moment", "security verification", "security check", "access denied"];

    public static bool LooksLikeCaptcha(IDocument document) =>
        CaptchaElements.Any(selector => document.QuerySelector(selector) is not null)
        || CaptchaTitles.Any(title => document.Title?.Contains(title, StringComparison.OrdinalIgnoreCase) == true);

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
