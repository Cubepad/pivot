using Pivot.Core.Images;

namespace Pivot.Core.Tests;

public sealed class SvgStyleInlinerTests
{
    private const string Ns = "xmlns=\"http://www.w3.org/2000/svg\"";

    [Fact]
    public void Class_rules_become_fill_attributes()
    {
        var svg = $"<svg {Ns}><style>.st0{{fill:#BB9753;}} .st1{{fill:#008348;}}</style><path class=\"st0\" d=\"M0 0\"/><path class=\"st1\" d=\"M1 1\"/></svg>";

        var result = SvgStyleInliner.Inline(svg);

        Assert.DoesNotContain("<style", result);
        Assert.DoesNotContain("class=", result);
        Assert.Contains("fill=\"#BB9753\"", result);
        Assert.Contains("fill=\"#008348\"", result);
    }

    [Fact]
    public void Multiple_classes_apply_in_order_and_style_attribute_wins()
    {
        var svg = $"<svg {Ns}><style>.a{{fill:#111111;stroke:#222222}} .b{{fill:#333333}}</style>" +
                  "<path class=\"a b\" d=\"M0 0\"/>" +
                  "<path class=\"a b\" style=\"fill:#444444\" fill=\"#999999\" d=\"M1 1\"/></svg>";

        var result = SvgStyleInliner.Inline(svg);

        var paths = System.Xml.Linq.XDocument.Parse(result).Descendants().Where(e => e.Name.LocalName == "path").ToArray();
        Assert.Equal("#333333", (string?)paths[0].Attribute("fill"));
        Assert.Equal("#222222", (string?)paths[0].Attribute("stroke"));
        Assert.Equal("#444444", (string?)paths[1].Attribute("fill"));
    }

    [Fact]
    public void Comma_selectors_and_comments_are_handled()
    {
        var svg = $"<svg {Ns}><style>/* c */ .a,.b{{fill:#123456;}} /* .c{{fill:#000000}} */ path{{fill:#ffffff}} @media x{{.d{{fill:#000000}}}}</style>" +
                  "<path class=\"a\" d=\"M0 0\"/><path class=\"b\" d=\"M1 1\"/><path class=\"c\" d=\"M2 2\"/></svg>";

        var result = SvgStyleInliner.Inline(svg);

        Assert.Equal(2, result.Split("fill=\"#123456\"").Length - 1);
        Assert.DoesNotContain("#000000", result);
        Assert.DoesNotContain("#ffffff", result);
    }

    [Fact]
    public void Svg_without_style_is_unchanged()
    {
        var svg = $"<svg {Ns}><path fill=\"#008348\" d=\"M0 0\"/></svg>";

        Assert.Same(svg, SvgStyleInliner.Inline(svg));
    }

    [Fact]
    public void Malformed_svg_is_returned_unchanged()
    {
        var svg = "<svg><style>.a{fill:red}</style><path class=\"a\"></svg";

        Assert.Same(svg, SvgStyleInliner.Inline(svg));
    }

    [Fact]
    public void Real_celtics_logo_has_no_style_and_inline_fills()
    {
        var original = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "celtics_logo.svg"));
        Assert.Contains("<style", original);

        var result = SvgStyleInliner.Inline(original);

        Assert.DoesNotContain("<style", result);
        Assert.DoesNotContain("class=", result);
        Assert.Contains("fill=\"#008348\"", result);
    }

    [Fact]
    public void Svg_with_a_doctype_is_still_converted()
    {
        var svg = $"<?xml version=\"1.0\"?><!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd\"><svg {Ns}><style>.st0{{fill:#BB9753;}}</style><path class=\"st0\" d=\"M0 0\"/></svg>";

        var result = SvgStyleInliner.Inline(svg);

        Assert.DoesNotContain("<style", result);
        Assert.Contains("fill=\"#BB9753\"", result);
    }
}
