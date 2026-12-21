using Oakhaven.Core;

namespace Oakhaven.UnitTests;

public sealed class RichTextTests
{
    private static string Render(string value) => RichText.ToHtml(value, id => id == 7 ? "/fixtures" : null);

    [Theory]
    [InlineData("")]
    [InlineData("Plain words")]
    [InlineData("<p>One</p><p>Two &amp; three</p>")]
    [InlineData("<h3>Title</h3><h4>Sub</h4><p>Line<br>break<br/>and<br />more</p>")]
    [InlineData("<ul><li>One</li><li>Two<ol><li>Nested</li></ol></li></ul>")]
    [InlineData("<ul>\n  <li>Spaced</li>\n</ul>")]
    [InlineData("<p><strong>Bold <em>both</em></strong> <a href=\"page:7\">page</a></p>")]
    [InlineData("<p><a href=\"https://example.com/a?b=1&amp;c=2\">web</a> <a href=\"mailto:team@example.com\">mail</a></p>")]
    [InlineData("<p>A > B is fine as text</p>")]
    public void AcceptsTheEditorsFormat(string value) => Assert.Null(RichText.Error(value));

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<p onclick=\"x()\">Hi</p>")]
    [InlineData("<P>Upper</P>")]
    [InlineData("<p>Unclosed")]
    [InlineData("<p><strong>Crossed</p></strong>")]
    [InlineData("<p><p>Nested paragraph</p></p>")]
    [InlineData("<strong><p>Block in inline</p></strong>")]
    [InlineData("<ul>Loose text</ul>")]
    [InlineData("<ul><p>Paragraph in list</p></ul>")]
    [InlineData("<li>Item outside list</li>")]
    [InlineData("<p><a href=\"javascript:alert(1)\">x</a></p>")]
    [InlineData("<p><a href=\"JAVASCRIPT:alert(1)\">x</a></p>")]
    [InlineData("<p><a href=\"page:0\">x</a></p>")]
    [InlineData("<p><a href=\"/relative\">x</a></p>")]
    [InlineData("<p><a href=\"https://example.com\" target=\"_blank\">x</a></p>")]
    [InlineData("<p><a href=\"https://a.com\"><a href=\"https://b.com\">x</a></a></p>")]
    [InlineData("<p>Less < than</p>")]
    [InlineData("<!-- comment -->")]
    [InlineData("<img src=x onerror=alert(1)>")]
    public void RejectsAnythingElse(string value) => Assert.NotNull(RichText.Error(value));

    [Fact]
    public void RejectsOversizedAndDeeplyNestedText()
    {
        Assert.NotNull(RichText.Error(new string('a', RichText.MaxLength + 1)));
        Assert.NotNull(RichText.Error(string.Concat(Enumerable.Repeat("<strong>", 9)) + "x" +
            string.Concat(Enumerable.Repeat("</strong>", 9))));
    }

    [Fact]
    public void RenderingReencodesTextAndResolvesPageLinks()
    {
        Assert.Equal("<p>Tom &amp; Jerry &lt;b&gt;</p>", Render("<p>Tom & Jerry &lt;b&gt;</p>"));
        Assert.Equal("<p><a href=\"/fixtures\">Fixtures</a> and missing</p>",
            Render("<p><a href=\"page:7\">Fixtures</a> and <a href=\"page:8\">missing</a></p>"));
        Assert.Equal("<p><a href=\"https://example.com/?a=1&amp;b=2\">web</a></p>",
            Render("<p><a href=\"https://example.com/?a=1&amp;b=2\">web</a></p>"));
        Assert.Equal("<p>line<br>break</p>", Render("<p>line<br />break</p>"));
        // Stored text that fails validation is shown as text, never as markup.
        Assert.Equal("<p>&lt;script&gt;x&lt;/script&gt;</p>", Render("<script>x</script>"));
    }

    [Fact]
    public void PlainTextAndLinksAreReadForSearchAndReferenceChecks()
    {
        const string value = "<h3>Match&nbsp;day</h3><p>Park <a href=\"page:7\">north</a> or <a href=\"page:9\">south</a>" +
                             " · <a href=\"page:7\">again</a></p><ul><li>One</li><li>Two</li></ul>";
        Assert.Equal("Match day Park north or south · again One Two", RichText.PlainText(value));
        Assert.Equal([7, 9], RichText.PageLinks(value));
    }

    [Fact]
    public void FieldsValidateFormatAndLinkTargets()
    {
        var field = new PropertyGroup("Text", new Field("body", "Body", Input: "richtext")).Fields[0];
        Assert.Null(field.ValueError("<p><a href=\"page:7\">x</a></p>", available: (id, _) => id == 7));
        Assert.Contains("not published", field.ValueError("<p><a href=\"page:8\">x</a></p>", available: (id, _) => id == 7));
        Assert.Equal("Use only the formatting the editor provides.", field.ValueError("<div>x</div>"));
    }
}
