using System.Text.Json;
using System.Text.Json.Serialization;

namespace LeaveNow.Core.Profiles;

public enum SkillLevel
{
    Familiar,
    Working,
    Strong,
    Expert,
}

/// <summary>A skill, with how long and how well the user has used it when they've said.</summary>
/// <param name="Group">The label the resume lists it under, such as "Backend"; empty when it has none.</param>
[JsonConverter(typeof(SkillJsonConverter))]
public sealed record Skill(string Name, int? Years = null, SkillLevel? Level = null, string Group = "");

/// <summary>
/// Writes <c>{"name", "years", "level", "group"}</c>. Also reads a plain string as a skill with only a name, because
/// profiles saved before skills had years and levels stored them that way. A missing group reads as empty.
/// </summary>
public sealed class SkillJsonConverter : JsonConverter<Skill>
{
    public override Skill Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new Skill(reader.GetString()!);
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"A skill must be a string or an object, not {reader.TokenType}.");
        }

        var name = "";
        int? years = null;
        SkillLevel? level = null;
        var group = "";
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var property = reader.GetString()?.ToLowerInvariant();
            reader.Read();
            switch (property)
            {
                case "name":
                    name = reader.GetString() ?? "";
                    break;
                case "years":
                    years = reader.TokenType == JsonTokenType.Null ? null : reader.GetInt32();
                    break;
                case "level":
                    level = reader.TokenType == JsonTokenType.Null ? null : ParseLevel(reader.GetString());
                    break;
                case "group":
                    group = reader.GetString() ?? "";
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        return new Skill(name, years, level, group);
    }

    private static SkillLevel ParseLevel(string? text) =>
        Enum.TryParse<SkillLevel>(text, ignoreCase: true, out var level) && Enum.IsDefined(level)
            ? level
            : throw new JsonException($"'{text}' is not a skill level.");

    public override void Write(Utf8JsonWriter writer, Skill value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("name", value.Name);
        if (value.Years is { } years)
        {
            writer.WriteNumber("years", years);
        }
        else
        {
            writer.WriteNull("years");
        }

        if (value.Level is { } level)
        {
            writer.WriteString("level", level.ToString());
        }
        else
        {
            writer.WriteNull("level");
        }

        writer.WriteString("group", value.Group);
        writer.WriteEndObject();
    }
}
