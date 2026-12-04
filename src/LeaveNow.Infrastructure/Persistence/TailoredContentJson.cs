using System.Text.Json;
using LeaveNow.Core.Tailoring;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace LeaveNow.Infrastructure.Persistence;

/// <summary>Stores <see cref="TailoredContent"/> as one jsonb column.</summary>
internal static class TailoredContentJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static readonly ValueConverter<TailoredContent, string> Converter = new(
        content => JsonSerializer.Serialize(content, Options),
        json => JsonSerializer.Deserialize<TailoredContent>(json, Options)!);

    // Records compare lists by reference, so compare the serialized JSON to detect edits inside lists.
    public static readonly ValueComparer<TailoredContent> Comparer = new(
        (a, b) => JsonSerializer.Serialize(a, Options) == JsonSerializer.Serialize(b, Options),
        content => JsonSerializer.Serialize(content, Options).GetHashCode(),
        content => JsonSerializer.Deserialize<TailoredContent>(JsonSerializer.Serialize(content, Options), Options)!);
}
