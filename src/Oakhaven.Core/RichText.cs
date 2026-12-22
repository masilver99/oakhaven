using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Oakhaven.Core;

/// <summary>
/// Formatted text stored as a strict HTML subset: paragraphs, two heading levels, lists, bold, italic, line breaks and
/// links. Values outside the subset are rejected rather than cleaned, and rendering re-encodes every token, so stored
/// text can never reach a page as markup the editor did not produce.
/// </summary>
public static partial class RichText
{
    public const int MaxLength = 10000;
    private const int MaxDepth = 8;

    private static readonly HashSet<string> Lists = ["ul", "ol"];

    private enum Kind { Text, Open, Close, Break }
    private readonly record struct Token(Kind Kind, string Value, string? Href = null);

    [GeneratedRegex(@"\G<(?:(?<close>/)(?<name>p|h3|h4|ul|ol|li|strong|em|a)>|(?<name>p|h3|h4|ul|ol|li|strong|em)>|(?<name>br)\s?/?>|(?<name>a) href=""(?<href>[^""<>]{1,2000})"">)",
        RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"\Amailto:[^\s@/?#]+@[^\s@/?#]+\.[^\s@/?#]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex MailPattern();

    /// <summary>Null when the value is well-formed rich text, otherwise the reason it is not.</summary>
    public static string? Error(string value) => Parse(value, out _);

    /// <summary>True for the link destinations the editor can produce: a page, a web address or an email address.</summary>
    public static bool IsLinkTarget(string href) =>
        Field.TryPage(href, out _) || Field.IsWebAddress(href) || MailPattern().IsMatch(href);

    /// <summary>The pages this text links to, so publishing, moves and Trash can check them.</summary>
    public static IReadOnlyList<int> PageLinks(string value) =>
        Parse(value, out var tokens) != null ? [] :
            tokens.Where(t => t.Href != null && Field.TryPage(t.Href, out _))
                .Select(t => { Field.TryPage(t.Href!, out var id); return id; }).Distinct().ToList();

    /// <summary>
    /// Safe HTML for a page. Page links are resolved through <paramref name="resolvePage"/>; a link whose target is
    /// unavailable keeps its text. Invalid stored text is shown escaped rather than dropped.
    /// </summary>
    public static string ToHtml(string value, Func<int, string?> resolvePage)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (Parse(value, out var tokens) != null)
            return "<p>" + WebUtility.HtmlEncode(value) + "</p>";
        var html = new StringBuilder(value.Length + 32);
        var dropped = new Stack<bool>();
        foreach (var token in tokens)
        {
            switch (token.Kind)
            {
                case Kind.Text:
                    html.Append(WebUtility.HtmlEncode(WebUtility.HtmlDecode(token.Value)));
                    break;
                case Kind.Break:
                    html.Append("<br>");
                    break;
                case Kind.Open when token.Href is string href:
                    var target = Field.TryPage(href, out var id) ? resolvePage(id) : href;
                    dropped.Push(target == null);
                    if (target != null) html.Append("<a href=\"").Append(WebUtility.HtmlEncode(target)).Append("\">");
                    break;
                case Kind.Open:
                    html.Append('<').Append(token.Value).Append('>');
                    break;
                case Kind.Close when token.Value == "a":
                    if (!dropped.Pop()) html.Append("</a>");
                    break;
                case Kind.Close:
                    html.Append("</").Append(token.Value).Append('>');
                    break;
            }
        }
        return html.ToString();
    }

    /// <summary>The words of the text without markup, for search and excerpts.</summary>
    public static string PlainText(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (Parse(value, out var tokens) != null) return value;
        var text = new StringBuilder(value.Length);
        foreach (var token in tokens)
        {
            if (token.Kind == Kind.Text) text.Append(WebUtility.HtmlDecode(token.Value));
            else if (token.Kind == Kind.Break || token.Value is "p" or "h3" or "h4" or "li") text.Append(' ');
        }
        return string.Join(' ', text.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static string? Parse(string value, out List<Token> tokens)
    {
        tokens = [];
        if (value.Length > MaxLength) return $"Keep formatted text under {MaxLength:N0} characters.";
        if (value.Contains('\0')) return "Remove the unsupported characters.";
        var open = new Stack<string>();
        var at = 0;
        while (at < value.Length)
        {
            var next = value.IndexOf('<', at);
            if (next != at)
            {
                var text = next < 0 ? value[at..] : value[at..next];
                // Lists hold only items. Whitespace between them is layout, not content.
                if (open.TryPeek(out var parent) && Lists.Contains(parent))
                {
                    if (!string.IsNullOrWhiteSpace(text)) return "Put list text inside a list item.";
                }
                else tokens.Add(new(Kind.Text, text));
                if (next < 0) break;
                at = next;
            }
            var match = TagPattern().Match(value, at);
            if (!match.Success) return "Use only the formatting the editor provides.";
            at += match.Length;
            var name = match.Groups["name"].Value;
            open.TryPeek(out var current);
            if (match.Groups["close"].Success)
            {
                if (current != name) return "Close formatting in the order it was opened.";
                open.Pop();
                tokens.Add(new(Kind.Close, name));
                continue;
            }
            if (name == "br")
            {
                if (current != null && Lists.Contains(current)) return "Put list text inside a list item.";
                tokens.Add(new(Kind.Break, name));
                continue;
            }
            var allowed = name switch
            {
                // Paragraphs and headings sit at the top level only.
                "p" or "h3" or "h4" => current == null,
                // Lists sit at the top level or nest inside an item.
                "ul" or "ol" => current is null or "li",
                "li" => current is "ul" or "ol",
                // Formatting sits inside text, never directly in a list, and links never nest.
                _ => current is null || !Lists.Contains(current) && (name != "a" || !open.Contains("a"))
            };
            if (!allowed) return "Use only the formatting the editor provides.";
            if (open.Count == MaxDepth) return "Simplify the nested formatting.";
            string? href = null;
            if (name == "a")
            {
                href = WebUtility.HtmlDecode(match.Groups["href"].Value);
                if (!IsLinkTarget(href)) return "Link to a page, an HTTP or HTTPS address, or an email address.";
            }
            open.Push(name);
            tokens.Add(new(Kind.Open, name, href));
        }
        return open.Count == 0 ? null : "Close every paragraph, list and format.";
    }
}
