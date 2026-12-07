using System.Text.RegularExpressions;
using System.Web;
using AngleSharp.Dom;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>
/// LinkedIn's search results (the /jobs/search-results/ layout) and job pages, read from rendered HTML. LinkedIn's
/// CSS class names are generated and change, so this reads only data-testid, componentkey and
/// aria-label attributes, element order, URLs and visible text.
/// </summary>
public static partial class LinkedInPages
{
    public const string Name = "LinkedIn";
    public const int PageSize = 25;
    private static readonly Uri Origin = new("https://www.linkedin.com/");
    private static readonly string[] LoginPaths = ["/login", "/uas/login", "/authwall", "/checkpoint/lg/", "/signup"];
    private const string DismissButton = "[aria-label^='Dismiss '][aria-label$=' job']";

    // LinkedIn's search-results page ignores a typed location and shows the member's own region; only geoId filters.
    // Seen 2026-12-07: location=Singapore returned Kuala Lumpur jobs, geoId=102454443 returned Singapore ones.
    private static readonly Dictionary<string, string> GeoIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Malaysia"] = "106808692",
        ["Singapore"] = "102454443",
    };

    public static Uri SearchUrl(SavedSearch search, int pageNumber)
    {
        var location = string.IsNullOrWhiteSpace(search.Location) ? "Malaysia" : search.Location.Trim();
        var where = GeoIds.TryGetValue(location, out var geoId)
            ? $"geoId={geoId}"
            : $"location={Uri.EscapeDataString(location)}";
        var query = $"keywords={Uri.EscapeDataString(search.Keywords.Trim())}&{where}";
        if (pageNumber > 1)
        {
            query += $"&start={(pageNumber - 1) * PageSize}";
        }

        return new Uri(Origin, $"/jobs/search-results/?{query}");
    }

    public static string JobUrl(string jobId) => new Uri(Origin, $"/jobs/view/{jobId}/").AbsoluteUri;

    public static SearchPage ParseSearch(string html, Uri url, DateTimeOffset now)
    {
        var document = HtmlText.Parse(html);
        ThrowIfBlocked(document, url);
        // Both layouts LinkedIn serves give every card exactly one "Dismiss <title> job" button, but only one marks the card
        // with data-view-name, so a card is the widest element around its button that holds no other card's button.
        var cards = document.QuerySelectorAll(DismissButton)
            .Select(button => button.Ancestors<IElement>().TakeWhile(element => element.QuerySelectorAll(DismissButton).Length == 1).LastOrDefault())
            .OfType<IElement>()
            .ToList();
        if (cards.Count == 0)
        {
            if (document.Body?.TextContent.Contains("No matching jobs found", StringComparison.OrdinalIgnoreCase) == true)
            {
                return new SearchPage([], HasNextPage: false);
            }

            throw LoggedOutOrUnexpected(document, "job cards", url);
        }

        var jobs = cards.Select(card => ReadCard(card, now)).OfType<JobSummary>().ToList();
        if (jobs.Count == 0)
        {
            throw SitePages.Unexpected(Name, "readable job cards", url);
        }

        var hasNext = document.QuerySelector("[data-testid='pagination-controls-next-button-visible']") is not null;
        return new SearchPage(jobs, hasNext);
    }

    public static JobDetails ParseDetails(string html, Uri url)
    {
        var document = HtmlText.Parse(html);
        ThrowIfBlocked(document, url);
        // Since 2026-12-03 LinkedIn also serves job pages without data-view-name attributes, so find the section by its heading.
        var about = document.QuerySelectorAll("h2").FirstOrDefault(heading => HtmlText.Line(heading) == "About the job")
            ?.Ancestors<IElement>().FirstOrDefault(element => element.QuerySelector("[data-testid='expandable-text-box']") is not null)
            ?? throw LoggedOutOrUnexpected(document, "\"About the job\" section", url);

        // The whole text is in the page behind a "… more" button; drop that button and the "About the job" heading.
        var copy = (IElement)about.Clone(deep: true);
        foreach (var extra in copy.QuerySelectorAll("h2, [data-testid='expandable-text-button']").ToList())
        {
            extra.Remove();
        }

        var apply = document.QuerySelector($"[aria-label^='Easy Apply'], {CompanySiteApply}");
        return new JobDetails(HtmlText.Lines(copy), ReadApply(apply));
    }

    private static JobSummary? ReadCard(IElement card, DateTimeOffset now)
    {
        // Cards have no links: the ID is only in this attribute, and the visible title repeats itself in hidden text.
        var id = card.QuerySelector("[componentkey^='job-card-component-ref-']")?.GetAttribute("componentkey")?["job-card-component-ref-".Length..];
        var title = DismissLabel().Match(card.QuerySelector(DismissButton)?.GetAttribute("aria-label") ?? "");
        var paragraphs = card.QuerySelectorAll("p").Select(HtmlText.Line).ToList();
        if (string.IsNullOrEmpty(id) || !id.All(char.IsAsciiDigit) || !title.Success || paragraphs.Count < 3 || paragraphs[1].Length == 0)
        {
            return null;
        }

        // The card's paragraphs are, in order: title, company, location, then badges such as "Posted 3 weeks ago".
        var posted = paragraphs.FirstOrDefault(text => text.StartsWith("Posted ", StringComparison.Ordinal));
        return new JobSummary(
            id,
            title.Groups["title"].Value.Trim(),
            paragraphs[1],
            paragraphs[2].Length > 0 ? paragraphs[2] : null,
            JobUrl(id),
            SalaryText: null,
            PostedAge.Parse(posted, now));
    }

    internal const string CompanySiteApply = "[aria-label='Apply on company website']";

    /// <summary>
    /// Easy Apply is a button. Applying on the company's site is either a link through LinkedIn's /safety/go/?url=
    /// warning page, or a button that first asks whether to share the profile and then opens the company's site.
    /// </summary>
    private static ApplyType ReadApply(IElement? apply)
    {
        if (apply is null)
        {
            return ApplyType.Unknown;
        }

        if (apply.GetAttribute("aria-label")?.StartsWith("Easy Apply", StringComparison.OrdinalIgnoreCase) == true)
        {
            return ApplyType.InSite;
        }

        if (apply.LocalName == "button")
        {
            return ApplyType.External;
        }

        if (apply.LocalName != "a" || apply.GetAttribute("href") is not { } href)
        {
            return ApplyType.Unknown;
        }

        var link = new Uri(Origin, href);
        var target = link.AbsolutePath.StartsWith("/safety/go", StringComparison.Ordinal)
            ? HttpUtility.ParseQueryString(link.Query)["url"]
            : link.AbsoluteUri;
        return Uri.TryCreate(target, UriKind.Absolute, out var targetUri) && !JobSites.IsOnSite(JobSource.LinkedIn, targetUri)
            ? ApplyType.External
            : ApplyType.Unknown;
    }

    internal static void ThrowIfBlocked(IDocument document, Uri url)
    {
        var path = url.AbsolutePath;
        if (path.StartsWith("/checkpoint/challenge", StringComparison.OrdinalIgnoreCase) || SitePages.LooksLikeCaptcha(document))
        {
            throw SitePages.Captcha(Name, url);
        }

        if (LoginPaths.Any(login => path.StartsWith(login, StringComparison.OrdinalIgnoreCase))
            || document.QuerySelector("input[name='session_password']") is not null)
        {
            throw SitePages.LoggedOut(Name, url);
        }
    }

    /// <summary>
    /// The expected part of the page is missing. Every page captured while logged in, in both layouts, has the "Me" menu
    /// in the top bar; without it this is most likely LinkedIn's public, logged-out page.
    /// </summary>
    private static SiteProblemException LoggedOutOrUnexpected(IDocument document, string what, Uri url) =>
        document.QuerySelector("[componentkey^='meMenu']") is null
            ? SitePages.LoggedOut(Name, url)
            : SitePages.Unexpected(Name, what, url);

    [GeneratedRegex(@"^Dismiss (?<title>.+) job$")]
    private static partial Regex DismissLabel();
}
