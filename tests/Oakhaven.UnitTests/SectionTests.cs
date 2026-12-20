using System.Text.Json;
using Oakhaven.Core;

namespace Oakhaven.UnitTests;

public sealed class SectionTests
{
    private static PageDefinitionsBuilder Definitions()
    {
        var cms = new PageDefinitionsBuilder();
        cms.Page("page", "Page");
        cms.Content("notice", "Notice");
        cms.Position("top", "Top");
        cms.Widget<string>("text", "Text", "TextView", [new("body", "Body", "General", Required: true)],
            data => data.Value("body"), body => body.Length > 10 ? "Too long" : null);
        cms.Widget("shared", "Notice", "NoticeView", [], sourceType: "notice", maximum: 1);
        cms.Section("panel", "Panel", "PanelView", ["text", "shared"], maximum: 2);
        cms.Section("strip", "Strip", "StripView", ["text"]);
        return cms;
    }

    private static WidgetInstance Text(string body = "Hello") =>
        new(Guid.NewGuid(), "text", 1, new Dictionary<string, string> { ["body"] = body });

    private static WidgetInstance Notice() => new(Guid.NewGuid(), "shared", 1, new Dictionary<string, string>(), 3);
    private static SectionInstance Panel(params WidgetInstance[] widgets) =>
        new(Guid.NewGuid(), "panel", 1, "top", "News", widgets);
    private static Document Page(params SectionInstance[] sections) =>
        new(new Dictionary<string, string>(), [], Sections: sections);

    [Fact]
    public void OrderedInstancesRoundTripAndLegacyRevisionsRemainReadable()
    {
        var layout = Definitions().Build().Layout;
        var page = Page(Panel(Text(), Notice()), Panel(Text()));
        var copy = JsonSerializer.Deserialize<Document>(JsonSerializer.Serialize(page))!;
        Assert.True(layout.Accepts(copy, true));
        Assert.Equal(page.Sections!.Select(s => s.Id), copy.Sections!.Select(s => s.Id));
        Assert.Equal(page.Sections![0].Widgets.Select(w => w.Id), copy.Sections![0].Widgets.Select(w => w.Id));
        Assert.True(layout.Accepts(JsonSerializer.Deserialize<Document>("""{"Fields":{},"Blocks":[]}""")!, true));
    }

    [Fact]
    public void RejectsUnknownAndInvalidLayoutsBeforePreviewOrStorage()
    {
        var layout = Definitions().Build().Layout;
        var widget = Text();
        var section = Panel(widget);
        Assert.False(layout.Accepts(Page(section), false));
        Assert.False(layout.Accepts(Page(section, section), true));
        Assert.False(layout.Accepts(Page(Panel(widget, widget)), true));
        Assert.False(layout.Accepts(Page(section with { Position = "missing" }), true));
        Assert.False(layout.Accepts(Page(section with { Type = "missing" }), true));
        Assert.False(layout.Accepts(Page(Panel(widget with { Version = 2 })), true));
        Assert.False(layout.Accepts(Page(Panel(widget with { Type = "unknown" })), true));
        Assert.False(layout.Accepts(Page(Panel(Notice()) with { Type = "strip" }), true));
        Assert.False(layout.Accepts(Page(Panel(Notice(), Notice())), true));
        Assert.False(layout.Accepts(Page(Panel(Text(), Text(), Text())), true));
        Assert.False(layout.Accepts(Page(Panel(widget with { SourceId = 9 })), true));
    }

    [Fact]
    public void IncompleteSettingsAndMissingSourcesBlockOnlyPublication()
    {
        var layout = Definitions().Build().Layout;
        var incomplete = Page(Panel(Text("")));
        Assert.True(layout.Accepts(incomplete, true));
        Assert.Contains("Body", layout.PublishError(incomplete, (_, _) => true));
        Assert.Contains("Too long", layout.PublishError(Page(Panel(Text("Over ten characters"))), (_, _) => true));
        Assert.Contains("published source", layout.PublishError(Page(Panel(Notice())), (_, _) => false));
        Assert.Null(layout.PublishError(Page(Panel(Notice())), (id, key) => id == 3 && key == "notice"));
    }

    [Fact]
    public void RegistrationRejectsDuplicatesUnknownBindingsAndMissingSources()
    {
        var cms = Definitions();
        Assert.Throws<ArgumentException>(() => cms.Position("TOP", "Duplicate"));
        Assert.Throws<ArgumentException>(() => cms.Section("empty", "Empty", "View", []));
        cms.Section("unknown", "Unknown", "View", ["missing"]);
        Assert.Throws<InvalidOperationException>(() => cms.Build());
        var other = Definitions();
        other.Widget("wrong", "Wrong", "View", [], sourceType: "page");
        Assert.Throws<InvalidOperationException>(() => other.Build());
    }
}
