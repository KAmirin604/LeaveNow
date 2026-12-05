using System.Text.Json;
using System.Text.Json.Serialization;
using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using Microsoft.Extensions.Logging;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>A site's result pages, listings and apply form, served from memory.</summary>
public sealed record SiteFixture
{
    public List<List<JobSummary>> Pages { get; init; } = [];
    /// <summary>Listings by URL. A URL missing here fails like a page whose layout changed.</summary>
    public Dictionary<string, JobDetails> Details { get; init; } = [];
    /// <summary>When set, every search throws this problem, as the real adapter would on that page.</summary>
    public SiteProblem? SearchProblem { get; init; }
    /// <summary>The scripted apply form every in-site job of this site gets. Null: the site can't apply.</summary>
    public List<FormStep>? ApplyForm { get; init; }
    /// <summary>When set, every apply throws this problem.</summary>
    public SiteProblem? ApplyProblem { get; init; }
    /// <summary>Submit is pressed but the success page never shows (milestone 6b decision 4).</summary>
    public bool SubmitUnconfirmed { get; init; }
}

/// <summary>
/// An <see cref="IJobSite"/> that never touches the network. Tests build it in code; a verification run loads it from
/// the file named by Discovery:FixtureFile, so the real app can be driven end to end without LinkedIn or JobStreet.
/// Its apply form is filled step by step like a real one, and the screenshot is an image of the filled fields.
/// </summary>
public sealed class FixtureJobSite(JobSource source, SiteFixture fixture, ILogger<FixtureJobSite>? logger = null) : IJobSite
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public JobSource Source => source;
    public bool CanApply => fixture.ApplyForm is not null;
    public List<int> PagesRequested { get; } = [];
    public List<string> DetailsRequested { get; } = [];
    /// <summary>Jobs whose form was opened, by URL.</summary>
    public List<string> FormsOpened { get; } = [];
    /// <summary>Jobs whose form was submitted, by URL.</summary>
    public List<string> Submitted { get; } = [];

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

    public Task<ApplyResult> ApplyAsync(JobPosting job, ResumeFile resume, AnswerResolver answers, bool dryRun, CancellationToken cancellationToken)
    {
        var form = fixture.ApplyForm ?? throw new NotSupportedException($"Fixture {source} has no apply form.");
        FormsOpened.Add(job.Url);
        if (fixture.ApplyProblem is { } problem)
        {
            throw new SiteProblemException(problem, $"Fixture {source} apply form shows a {problem} page.");
        }

        var filled = new List<FilledField>();
        foreach (var step in form)
        {
            switch (answers.Fill(step))
            {
                case StepFill.Unknown unknown:
                    return Task.FromResult<ApplyResult>(new ApplyResult.NeedsAnswers(unknown.Fields));
                case StepFill.Ready ready:
                    filled.AddRange(ready.Fields);
                    break;
            }
        }

        var screenshot = Render(job, resume, filled, dryRun);
        if (dryRun)
        {
            logger?.LogInformation("Fixture {Site} form for {Url} filled and left before Submit (dry run)", source, job.Url);
            return Task.FromResult<ApplyResult>(new ApplyResult.StoppedBeforeSubmit(screenshot));
        }

        Submitted.Add(job.Url);
        if (fixture.SubmitUnconfirmed)
        {
            logger?.LogInformation("Fixture {Site} form submitted for {Url} without a success page", source, job.Url);
            return Task.FromResult<ApplyResult>(new ApplyResult.Unconfirmed(screenshot, "After Submit the page was still the review step."));
        }

        logger?.LogInformation("Fixture {Site} form submitted for {Url}", source, job.Url);
        return Task.FromResult<ApplyResult>(new ApplyResult.Submitted(screenshot));
    }

    public static IReadOnlyDictionary<JobSource, SiteFixture> LoadFile(string path) =>
        JsonSerializer.Deserialize<Dictionary<JobSource, SiteFixture>>(File.ReadAllText(path), Json) ?? [];

    private static byte[] Render(JobPosting job, ResumeFile resume, IReadOnlyList<FilledField> filled, bool dryRun) =>
        Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A5.Landscape());
                page.Margin(20);
                page.Content().Column(column =>
                {
                    column.Spacing(4);
                    column.Item().Text($"{job.Title} at {job.Company}").Bold().FontSize(14);
                    column.Item().Text(dryRun ? "Dry run: filled, not submitted" : "Submitted").Italic();
                    foreach (var field in filled)
                    {
                        var value = field.Field.Kind == FieldKind.File ? resume.UploadName : field.Answer.Value;
                        column.Item().Text(text =>
                        {
                            text.Span(field.Field.Label + ": ").SemiBold();
                            text.Span(value);
                        });
                    }
                });
            }))
            .GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 96 })
            .First();
}
