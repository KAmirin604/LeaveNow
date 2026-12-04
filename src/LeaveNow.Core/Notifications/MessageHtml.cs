using System.Text;

namespace LeaveNow.Core.Notifications;

/// <summary>Text helpers for Telegram's HTML formatting.</summary>
public static class MessageHtml
{
    private const int ItemLength = 120;
    private const int MoreLineRoom = 40;

    /// <summary>Escapes the characters Telegram's HTML parser reads as markup. The quote matters inside an href.</summary>
    public static string Escape(string text) => text
        .Replace("&", "&amp;")
        .Replace("<", "&lt;")
        .Replace(">", "&gt;")
        .Replace("\"", "&quot;");

    /// <summary>At most <paramref name="max"/> characters, ending in an ellipsis when cut. Never splits a surrogate pair.</summary>
    public static string Cut(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        var keep = max - 1;
        if (char.IsHighSurrogate(text[keep - 1]))
        {
            keep--;
        }

        return text[..keep] + "…";
    }

    /// <summary>
    /// A heading and one escaped line per item, each cut to a readable length. Items that would take
    /// <paramref name="text"/> past <paramref name="maxLength"/> become one "and N more" line.
    /// </summary>
    public static void AppendList(StringBuilder text, string heading, IReadOnlyList<string> items, int maxLength)
    {
        if (items.Count == 0)
        {
            return;
        }

        text.Append("\n\n").Append(heading).Append(':');
        for (var i = 0; i < items.Count; i++)
        {
            var line = "\n- " + Escape(Cut(items[i], ItemLength));
            if (text.Length + line.Length > maxLength - MoreLineRoom)
            {
                text.Append($"\n- and {items.Count - i} more");
                return;
            }

            text.Append(line);
        }
    }
}
