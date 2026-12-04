namespace LeaveNow.Core.Notifications;

/// <summary>Text helpers for Telegram's HTML formatting.</summary>
public static class MessageHtml
{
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
}
