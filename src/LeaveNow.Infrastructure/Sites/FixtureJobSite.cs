using System.Text.Json;
using System.Text.Json.Serialization;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>A site's result pages and listings, served from memory.</summary>
public sealed record SiteFixture
{
    public List<List<JobSummary>> Pages { get; init; } = [];
    /// <summary>Listings by URL. A URL missing here fails like a page whose layout changed.</summary>
    public Dictionary<string, JobDetails> Details { get; init; } = [];
    /// <summary>When set, every search throws this problem, as the real adapter would on that page.</summary>
    public SiteProblem? SearchProblem { get; init; }
}

/// <summary>
/// An <see cref="IJobSite"/> that never touches the network. Tests build it in code; a verification run loads it from
/// the file named by Discovery:FixtureFile, so the real app can be driven end to end without LinkedIn or JobStreet.
/// </summary>
public sealed class FixtureJobSite(JobSource source, SiteFixture fixture) : IJobSite
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public JobSource Source => source;
    public List<int> PagesRequested { get; } = [];
    public List<string> DetailsRequested { get; } = [];

    public Task<SearchPage> SearchAsync(SavedSearch search, int pageNumber, CancellationToken cancellationToken)
    {
        PagesRequested.Add(pageNumber);
        if (fixture.SearchProblem is { } problem)
        {
            throw new SiteProblemException(problem, $"Fixture {source} search shows a {problem} page.");
        }

        var jobs = pageNumber <= fixture.Pages.Count ? fixture.Pages[pageNumber - 1] : [];
        return Task.FromResult(new SearchPage(jobs, pageNumber < fixture.Pages.Count));
    }

    public Task<JobDetails> GetDetailsAsync(string url, CancellationToken cancellationToken)
    {
        DetailsRequested.Add(url);
        return fixture.Details.TryGetValue(url, out var details)
            ? Task.FromResult(details)
            : Task.FromException<JobDetails>(new SiteProblemException(SiteProblem.PageFailed, $"Fixture {source} has no listing at {url}."));
    }

    public static IReadOnlyList<FixtureJobSite> LoadFile(string path)
    {
        var fixtures = JsonSerializer.Deserialize<Dictionary<JobSource, SiteFixture>>(File.ReadAllText(path), Json) ?? [];
        return fixtures.Select(pair => new FixtureJobSite(pair.Key, pair.Value)).ToList();
    }
}
