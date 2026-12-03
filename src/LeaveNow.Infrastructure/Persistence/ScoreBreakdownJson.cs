using System.Text.Json;
using LeaveNow.Core.Scoring;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace LeaveNow.Infrastructure.Persistence;

/// <summary>Stores <see cref="ScoreBreakdown"/> as one jsonb column. A record of ints, so its own equality is enough to detect changes.</summary>
internal static class ScoreBreakdownJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static readonly ValueConverter<ScoreBreakdown, string> Converter = new(
        breakdown => JsonSerializer.Serialize(breakdown, Options),
        json => JsonSerializer.Deserialize<ScoreBreakdown>(json, Options)!);
}
