using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using LeaveNow.Core.Jobs;
using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Capture;

public sealed record CaptureFiles(string RawHtml, string ScrubbedHtml);

public sealed class CaptureScrubException(IReadOnlyList<string> leftovers)
    : Exception($"Personal data survived scrubbing ({string.Join(", ", leftovers)}). Only the raw copy was saved; don't copy anything from this capture into tests.")
{
    public IReadOnlyList<string> Leftovers { get; } = leftovers;
}

/// <summary>
/// Saves real pages for writing and testing the site adapters (milestone 2b). The raw copy, with its screenshot, stays
/// in the git-ignored data folder; only the scrubbed copy may be copied into tests/.
/// </summary>
public sealed partial class CaptureStore(IOptions<StorageOptions> storage, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string RawDirectory => Path.Combine(storage.Value.DataDirectory, "captures", "raw");
    public string ScrubbedDirectory => Path.Combine(storage.Value.DataDirectory, "captures", "scrubbed");

    public async Task<CaptureFiles> SaveAsync(
        JobSource site,
        CaptureKind kind,
        Uri url,
        string html,
        byte[] screenshot,
        IReadOnlyList<PersonalTerm> terms,
        CancellationToken cancellationToken)
    {
        var capturedAt = clock.GetUtcNow();
        var name = $"{site.ToString().ToLowerInvariant()}-{KebabCase(kind.ToString())}-{capturedAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}";

        Directory.CreateDirectory(RawDirectory);
        var raw = Path.Combine(RawDirectory, name);
        await File.WriteAllTextAsync(raw + ".html", html, cancellationToken);
        await File.WriteAllBytesAsync(raw + ".png", screenshot, cancellationToken);
        await File.WriteAllTextAsync(raw + ".json", JsonSerializer.Serialize(new CaptureInfo(site, kind, url.ToString(), capturedAt), Json), cancellationToken);

        var page = CaptureScrubber.Scrub(html, terms);
        var address = CaptureScrubber.Scrub(url.ToString(), terms);
        var leftovers = page.Leftovers.Union(address.Leftovers).ToList();
        if (leftovers.Count > 0)
        {
            throw new CaptureScrubException(leftovers);
        }

        Directory.CreateDirectory(ScrubbedDirectory);
        var scrubbed = Path.Combine(ScrubbedDirectory, name);
        await File.WriteAllTextAsync(scrubbed + ".html", page.Html, cancellationToken);
        await File.WriteAllTextAsync(scrubbed + ".json", JsonSerializer.Serialize(new CaptureInfo(site, kind, address.Html, capturedAt), Json), cancellationToken);
        return new CaptureFiles(raw + ".html", scrubbed + ".html");
    }

    private sealed record CaptureInfo(JobSource Site, CaptureKind Kind, string Url, DateTimeOffset CapturedAt);

    private static string KebabCase(string value) => WordStart().Replace(value, "-$1").ToLowerInvariant();

    [GeneratedRegex("(?<=[a-z])([A-Z])")]
    private static partial Regex WordStart();
}
