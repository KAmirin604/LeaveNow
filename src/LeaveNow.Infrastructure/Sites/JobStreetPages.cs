using AngleSharp.Dom;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>
/// JobStreet Malaysia's search results and job pages, read from rendered HTML. JobStreet's CSS class names are
/// generated, so this reads only data-automation, data-job-id, aria-label and rel attributes, URLs and visible text.
/// </summary>
public static class JobStreetPages
{
    public const string Name = "JobStreet";
    /// <summary>Shown when a card names no company. Assumed: no captured card lacked one.</summary>
    public const string PrivateAdvertiser = "Private advertiser";
    private static readonly Uri Origin = new("https://my.jobstreet.com/");

    /// <summary>For example https://my.jobstreet.com/C%23-developer-jobs/in-Kuala-Lumpur?page=2, the site's own address format.</summary>
    public static Uri SearchUrl(SavedSearch search, int pageNumber)
    {
        var location = string.IsNullOrWhiteSpace(search.Location) ? "Malaysia" : search.Location;
        var path = $"/{Slug(search.Keywords)}-jobs/in-{Slug(location)}";
        return new Uri(Origin, pageNumber > 1 ? $"{path}?page={pageNumber}" : path);
    }

    public static string JobUrl(string jobId) => new Uri(Origin, $"/job/{jobId}").AbsoluteUri;

    public static SearchPage ParseSearch(string html, Uri url, DateTimeOffset now)
    {
        var document = HtmlText.Parse(html);
        ThrowIfBlocked(document, url);
        var cards = document.QuerySelectorAll("article[data-job-id]");
        if (cards.Length == 0)
        {
            if (HtmlText.Line(document.QuerySelector("[data-automation='jobCounter']")).StartsWith("0 ", StringComparison.Ordinal)
                || document.Body?.TextContent.Contains("No matching search results", StringComparison.OrdinalIgnoreCase) == true)
            {
                return new SearchPage([], HasNextPage: false);
            }

            throw SitePages.Unexpected(Name, "job cards", url);
        }

        var jobs = cards.Select(card => ReadCard(card, now)).OfType<JobSummary>().ToList();
        if (jobs.Count == 0)
        {
            throw SitePages.Unexpected(Name, "readable job cards", url);
        }

        var hasNext = document.QuerySelector("nav[aria-label='Pagination of results'] a[rel~='next']") is not null;
        return new SearchPage(jobs, hasNext);
    }

    public static JobDetails ParseDetails(string html, Uri url)
    {
        var document = HtmlText.Parse(html);
        ThrowIfBlocked(document, url);
        var ad = document.QuerySelector("[data-automation='jobDetailsPage'] [data-automation='jobAdDetails']")
            ?? throw SitePages.Unexpected(Name, "job description", url);

        return new JobDetails(
            HtmlText.Lines(ad),
            ReadApply(document.QuerySelector("[data-automation='job-detail-apply']")),
            SalaryText: NullIfEmpty(HtmlText.Line(document.QuerySelector("[data-automation='job-detail-salary']"))),
            Location: NullIfEmpty(HtmlText.Line(document.QuerySelector("[data-automation='job-detail-location']"))));
    }

    /// <summary>Null for a card without an ID or title, so one odd card doesn't fail the page.</summary>
    private static JobSummary? ReadCard(IElement card, DateTimeOffset now)
    {
        var id = card.GetAttribute("data-job-id");
        var title = HtmlText.Line(card.QuerySelector("[data-automation='jobTitle']"));
        if (string.IsNullOrEmpty(id) || !id.All(char.IsAsciiDigit) || title.Length == 0)
        {
            return null;
        }

        var company = HtmlText.Line(card.QuerySelector("[data-automation='jobCompany']"));
        return new JobSummary(
            id,
            title,
            company.Length > 0 ? company : PrivateAdvertiser,
            NullIfEmpty(HtmlText.Line(card.QuerySelector("[data-automation='jobCardLocation']"))),
            JobUrl(id),
            NullIfEmpty(HtmlText.Line(card.QuerySelector("[data-automation='jobSalary']"))),
            PostedAge.Parse(HtmlText.Line(card.QuerySelector("[data-automation='jobListingDate']")), now));
    }

    /// <summary>
    /// Every captured apply link says "Quick apply" (JobStreet's own form). A link without those words is assumed to
    /// lead to the company's site: no such page has been captured yet.
    /// </summary>
    private static ApplyType ReadApply(IElement? apply) =>
        apply is null ? ApplyType.Unknown
        : HtmlText.Line(apply).Contains("Quick apply", StringComparison.OrdinalIgnoreCase) ? ApplyType.InSite
        : ApplyType.External;

    internal static void ThrowIfBlocked(IDocument document, Uri url)
    {
        if (SitePages.LooksLikeCaptcha(document))
        {
            throw SitePages.Captcha(Name, url);
        }

        // JobStreet sign-in runs on SEEK's login service. Assumed: no login page has been captured.
        if (url.Host.StartsWith("login.", StringComparison.OrdinalIgnoreCase)
            || url.AbsolutePath.StartsWith("/oauth/login", StringComparison.OrdinalIgnoreCase)
            || url.AbsolutePath.StartsWith("/login", StringComparison.OrdinalIgnoreCase))
        {
            throw SitePages.LoggedOut(Name, url);
        }
    }

    private static string Slug(string text) =>
        string.Join('-', text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Uri.EscapeDataString));

    private static string? NullIfEmpty(string text) => text.Length > 0 ? text : null;
}
