using System.Text;
using LeaveNow.Core.Scoring;

namespace LeaveNow.Core.Notifications;

/// <summary>A job worth the user's answer (design §6): what the alert shows, built from the job and its full score.</summary>
public sealed record JobAlert(
    int JobId,
    string Title,
    string Company,
    string? Location,
    string? SalaryText,
    string Url,
    int Score,
    ScoreBreakdown? Breakdown,
    IReadOnlyList<string> TopMatches,
    IReadOnlyList<string> MissingSkills)
{
    /// <summary>Telegram's limit for one message.</summary>
    public const int MaxLength = 4096;

    private const int FieldLength = 200;
    private const int ItemLength = 120;
    private const int MoreLineRoom = 40;

    /// <summary>
    /// Telegram HTML. Every field comes from a job ad or from Claude, so each is escaped, and long fields are cut. The
    /// lists fill what room is left, so the message always fits.
    /// </summary>
    /// <param name="outcome">Shown on top once the user has answered (see <see cref="JobDecision.Describe"/>).</param>
    public string ToHtml(string? outcome = null)
    {
        var text = new StringBuilder();
        if (outcome is not null)
        {
            text.Append("<b>").Append(MessageHtml.Escape(outcome)).Append("</b>\n\n");
        }

        text.Append("<b>").Append(Field(Title)).Append("</b>\n");
        text.Append(Field(Company));
        if (!string.IsNullOrWhiteSpace(Location))
        {
            text.Append(", ").Append(Field(Location));
        }

        text.Append("\nSalary: ").Append(string.IsNullOrWhiteSpace(SalaryText) ? "not shown" : Field(SalaryText));
        text.Append("\nScore <b>").Append(Score).Append("</b>");
        if (Breakdown is { } parts)
        {
            text.Append($" (skills {parts.Skills}, seniority {parts.Seniority}, domain {parts.Domain}, location and salary {parts.LocationSalary})");
        }

        text.Append("\n<a href=\"").Append(MessageHtml.Escape(Url)).Append("\">Open the listing</a>");
        AppendList(text, "Top matches", TopMatches);
        AppendList(text, "Missing skills", MissingSkills);
        return text.ToString();
    }

    private static string Field(string value) => MessageHtml.Escape(MessageHtml.Cut(value, FieldLength));

    private static void AppendList(StringBuilder text, string heading, IReadOnlyList<string> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        text.Append("\n\n").Append(heading).Append(':');
        for (var i = 0; i < items.Count; i++)
        {
            var line = "\n- " + MessageHtml.Escape(MessageHtml.Cut(items[i], ItemLength));
            if (text.Length + line.Length > MaxLength - MoreLineRoom)
            {
                text.Append($"\n- and {items.Count - i} more");
                return;
            }

            text.Append(line);
        }
    }
}
