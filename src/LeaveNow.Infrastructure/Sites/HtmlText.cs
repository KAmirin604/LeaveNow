using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>Reads rendered site HTML into plain text.</summary>
public static partial class HtmlText
{
    private static readonly HashSet<string> BlockElements =
        ["address", "article", "blockquote", "br", "dd", "div", "dl", "dt", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li", "ol", "p", "section", "table", "tr", "ul"];

    public static IHtmlDocument Parse(string html) => new HtmlParser().ParseDocument(html);

    /// <summary>The element's text on one line with runs of whitespace collapsed; empty for a missing element.</summary>
    public static string Line(IElement? element) => element is null ? "" : Squash(element.TextContent);

    /// <summary>
    /// The element's text with one line per paragraph, list item or line break, and no blank lines. List items get no
    /// "- " prefix, because JobStreet nests paragraphs inside them.
    /// </summary>
    public static string Lines(IElement element)
    {
        var text = new StringBuilder();
        Append(element, text);
        return string.Join('\n', text.ToString().Split('\n').Select(Squash).Where(line => line.Length > 0));
    }

    private static string Squash(string text) => Whitespace().Replace(text, " ").Trim();

    private static void Append(INode node, StringBuilder text)
    {
        if (node is IText textNode)
        {
            text.Append(textNode.Data);
            return;
        }

        if (node is not IElement element)
        {
            return;
        }

        var block = BlockElements.Contains(element.LocalName);
        if (block)
        {
            text.Append('\n');
        }

        foreach (var child in element.ChildNodes)
        {
            Append(child, text);
        }

        if (block)
        {
            text.Append('\n');
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
