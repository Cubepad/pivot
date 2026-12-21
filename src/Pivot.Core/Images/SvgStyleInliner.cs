using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Pivot.Core.Images;

/// <summary>
/// Rewrites an SVG's <c>&lt;style&gt;</c> class rules as presentation attributes. WinUI's SvgImageSource ignores CSS,
/// so class-styled shapes (most NBA team logos) would otherwise render uncoloured.
/// </summary>
public static partial class SvgStyleInliner
{
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal)
    {
        "fill", "stroke", "stroke-width", "opacity", "fill-opacity", "stroke-opacity", "fill-rule",
        "stroke-linecap", "stroke-linejoin", "stroke-miterlimit", "display", "visibility", "clip-rule",
    };

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex CommentPattern();

    [GeneratedRegex(@"^\.[A-Za-z_][\w-]*$")]
    private static partial Regex ClassSelectorPattern();

    /// <summary>The SVG with class rules written onto each element; the input itself when there is nothing to do or it can't be parsed.</summary>
    public static string Inline(string svg)
    {
        try
        {
            XDocument doc;
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using (var reader = XmlReader.Create(new StringReader(svg), settings))
                doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);

            var styles = doc.Descendants().Where(e => e.Name.LocalName == "style").ToList();
            if (styles.Count == 0) return svg;

            var rules = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            foreach (var style in styles) ParseRules(style.Value, rules);
            foreach (var style in styles) style.Remove();

            foreach (var element in doc.Descendants())
            {
                var classAttr = element.Attribute("class");
                var styleAttr = element.Attribute("style");
                if (classAttr is null && styleAttr is null) continue;

                var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
                var matched = false;
                foreach (var name in (classAttr?.Value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!rules.TryGetValue(name, out var declarations)) continue;
                    matched = true;
                    foreach (var (property, value) in declarations) resolved[property] = value;
                }
                if (styleAttr is not null)
                    foreach (var (property, value) in ParseDeclarations(styleAttr.Value)) resolved[property] = value;

                foreach (var (property, value) in resolved) element.SetAttributeValue(property, value);
                if (matched) classAttr!.Remove();
            }

            var body = doc.Root!.ToString(SaveOptions.DisableFormatting);
            return doc.Declaration is { } declaration ? declaration + "\n" + body : body;
        }
        catch (Exception)
        {
            return svg;
        }
    }

    private static void ParseRules(string css, Dictionary<string, Dictionary<string, string>> rules)
    {
        css = CommentPattern().Replace(css, "");
        var position = 0;
        while (position < css.Length)
        {
            var open = css.IndexOf('{', position);
            if (open < 0) return;
            var selectorText = css[position..open].Trim();

            var depth = 1;
            var close = open + 1;
            for (; close < css.Length && depth > 0; close++)
            {
                if (css[close] == '{') depth++;
                else if (css[close] == '}') depth--;
            }
            position = close;
            if (depth > 0) return;   // unbalanced: nothing after this is trustworthy
            if (selectorText.StartsWith('@')) continue;

            var declarations = ParseDeclarations(css[(open + 1)..(close - 1)]);
            if (declarations.Count == 0) continue;
            foreach (var selector in selectorText.Split(',', StringSplitOptions.TrimEntries))
            {
                if (!ClassSelectorPattern().IsMatch(selector)) continue;
                var name = selector[1..];
                if (!rules.TryGetValue(name, out var existing)) rules[name] = existing = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (property, value) in declarations) existing[property] = value;
            }
        }
    }

    private static Dictionary<string, string> ParseDeclarations(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in text.Split(';'))
        {
            var colon = part.IndexOf(':');
            if (colon < 0) continue;
            var property = part[..colon].Trim().ToLowerInvariant();
            var value = part[(colon + 1)..].Trim();
            var important = value.IndexOf("!important", StringComparison.OrdinalIgnoreCase);
            if (important >= 0) value = value[..important].Trim();
            if (value.Length > 0 && Properties.Contains(property)) result[property] = value;
        }
        return result;
    }
}
