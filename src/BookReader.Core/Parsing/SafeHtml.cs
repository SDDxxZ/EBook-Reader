using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BookReader.Core.Parsing;

internal static partial class SafeHtml
{
    private static readonly HashSet<string> AllowedElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "section", "article", "h1", "h2", "h3", "h4", "h5", "h6", "br", "hr",
        "strong", "b", "em", "i", "u", "s", "blockquote", "ul", "ol", "li", "dl", "dt", "dd",
        "table", "thead", "tbody", "tfoot", "tr", "th", "td", "caption", "pre", "code", "img",
        "a", "sup", "sub", "span"
    };

    public static string ConvertNodes(IEnumerable<XNode> nodes, Func<XElement, string?>? imageSource = null) =>
        string.Concat(nodes.Select(node => ConvertNode(node, imageSource)));

    public static string ConvertElement(XElement element, Func<XElement, string?>? imageSource = null) =>
        ConvertNode(element, imageSource);

    public static string TextToHtml(string text) => WebUtility.HtmlEncode(text);

    private static string ConvertNode(XNode node, Func<XElement, string?>? imageSource)
    {
        if (node is XText text)
            return WebUtility.HtmlEncode(text.Value);

        if (node is not XElement element)
            return string.Empty;

        var name = element.Name.LocalName.ToLowerInvariant();
        if (name == "image")
            name = "img";
        else if (name == "div" && HasClass(element, "paragraph"))
            name = "p";
        if (name is "script" or "style" or "iframe" or "object" or "embed" or "form" or "svg" or "math")
            return string.Empty;
        if (!AllowedElements.Contains(name))
            return ConvertNodes(element.Nodes(), imageSource);

        var attributes = new StringBuilder();
        var id = (string?)element.Attribute("id") ?? (string?)element.Attribute(XNamespace.Xml + "id");
        if (IsSafeToken(id))
            attributes.Append(" id=\"").Append(WebUtility.HtmlEncode(id)).Append('"');
        var title = (string?)element.Attribute("title");
        if (!string.IsNullOrWhiteSpace(title))
            attributes.Append(" title=\"").Append(WebUtility.HtmlEncode(title)).Append('"');

        if (name == "a")
        {
            var href = (string?)element.Attribute("href") ?? (string?)element.Attribute(XLink + "href");
            if (href is not null && href.StartsWith('#') && IsSafeToken(href[1..]))
                attributes.Append(" href=\"#").Append(WebUtility.HtmlEncode(href[1..])).Append('"');
        }
        else if (name == "img")
        {
            var source = imageSource?.Invoke(element);
            if (source is not null && source.StartsWith("data:image/", StringComparison.Ordinal))
            {
                attributes.Append(" src=\"").Append(WebUtility.HtmlEncode(source)).Append('"');
                var alt = (string?)element.Attribute("alt");
                if (!string.IsNullOrWhiteSpace(alt))
                    attributes.Append(" alt=\"").Append(WebUtility.HtmlEncode(alt)).Append('"');
            }
        }
        else if (name is "td" or "th")
        {
            AppendPositiveInteger(attributes, "colspan", (string?)element.Attribute("colspan"));
            AppendPositiveInteger(attributes, "rowspan", (string?)element.Attribute("rowspan"));
        }

        var inner = ConvertNodes(element.Nodes(), imageSource);
        return name == "img"
            ? $"<img{attributes}/>"
            : $"<{name}{attributes}>{inner}</{name}>";
    }

    private static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

    private static bool HasClass(XElement element, string className) =>
        ((string?)element.Attribute("class"))?
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Contains(className, StringComparer.OrdinalIgnoreCase) == true;

    private static void AppendPositiveInteger(StringBuilder attributes, string name, string? value)
    {
        if (int.TryParse(value, out var number) && number is > 0 and <= 100)
            attributes.Append(' ').Append(name).Append("=\"").Append(number).Append('"');
    }

    private static bool IsSafeToken(string? value) =>
        !string.IsNullOrWhiteSpace(value) && SafeTokenRegex().IsMatch(value);

    [GeneratedRegex(@"^[A-Za-z0-9_.:-]{1,128}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeTokenRegex();
}
