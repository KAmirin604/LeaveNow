using System.Text.Json;
using LeaveNow.Core.Profiles;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace LeaveNow.Infrastructure.Persistence;

/// <summary>Stores <see cref="ProfileData"/> as one JSON text column.</summary>
internal static class ProfileDataJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static readonly ValueConverter<ProfileData, string> Converter = new(
        data => JsonSerializer.Serialize(data, Options),
        json => JsonSerializer.Deserialize<ProfileData>(json, Options) ?? new ProfileData());

    // Records compare lists by reference, so compare the serialized JSON to detect edits inside lists.
    public static readonly ValueComparer<ProfileData> Comparer = new(
        (a, b) => JsonSerializer.Serialize(a, Options) == JsonSerializer.Serialize(b, Options),
        data => JsonSerializer.Serialize(data, Options).GetHashCode(),
        data => JsonSerializer.Deserialize<ProfileData>(JsonSerializer.Serialize(data, Options), Options)!);
}
