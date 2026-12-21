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
        cms.AllowBlocks("page", "text", "shared");
        return cms;
    }

    private static WidgetInstance Text(string body = "Hello") =>
        new(Guid.NewGuid(), "text", 1, new Dictionary<string, string> { ["body"] = body });

    private static WidgetInstance Notice() => new(Guid.NewGuid(), "shared", 1, new Dictionary<string, string>(), 3);
    private static SectionInstance Panel(params WidgetInstance[] widgets) =>
        new(Guid.NewGuid(), "panel", 1, "top", "News", widgets);
    private static Document Page(params SectionInstance[] sections) =>
        new(new Dictionary<string, string>(), [], Sections: sections);
    private static Document Body(params WidgetInstance[] blocks) => new(new Dictionary<string, string>(), blocks);

    private static readonly PageDefinitions Built = Definitions().Build();
    private static readonly ContentDefinition Routed = Built.Get("page");
    private static readonly ContentDefinition Unrouted = Built.Get("notice");

    [Fact]
    public void OrderedInstancesRoundTripAndLegacyRevisionsRemainReadable()
    {
        var layout = Definitions().Build().Layout;
        var page = Page(Panel(Text(), Notice()), Panel(Text()));
        var copy = JsonSerializer.Deserialize<Document>(JsonSerializer.Serialize(page))!;
        Assert.True(layout.Accepts(copy, Routed));
        Assert.Equal(page.Sections!.Select(s => s.Id), copy.Sections!.Select(s => s.Id));
        Assert.Equal(page.Sections![0].Widgets.Select(w => w.Id), copy.Sections![0].Widgets.Select(w => w.Id));
        var legacy = JsonSerializer.Deserialize<Document>("""{"Fields":{},"Blocks":[]}""")!;
        Assert.Empty(legacy.Body);
        Assert.True(layout.Accepts(legacy, Routed));
    }

    [Fact]
    public void RejectsUnknownAndInvalidLayoutsBeforePreviewOrStorage()
    {
        var layout = Definitions().Build().Layout;
        var widget = Text();
        var section = Panel(widget);
        Assert.False(layout.Accepts(Page(section), Unrouted));
        Assert.False(layout.Accepts(Page(section, section), Routed));
        Assert.False(layout.Accepts(Page(Panel(widget, widget)), Routed));
        Assert.False(layout.Accepts(Page(section with { Position = "missing" }), Routed));
        Assert.False(layout.Accepts(Page(section with { Type = "missing" }), Routed));
        Assert.False(layout.Accepts(Page(Panel(widget with { Version = 2 })), Routed));
        Assert.False(layout.Accepts(Page(Panel(widget with { Type = "unknown" })), Routed));
        Assert.False(layout.Accepts(Page(Panel(Notice()) with { Type = "strip" }), Routed));
        Assert.False(layout.Accepts(Page(Panel(Notice(), Notice())), Routed));
        Assert.False(layout.Accepts(Page(Panel(Text(), Text(), Text())), Routed));
        Assert.False(layout.Accepts(Page(Panel(widget with { SourceId = 9 })), Routed));
    }

    [Fact]
    public void IncompleteSettingsAndMissingSourcesBlockOnlyPublication()
    {
        var layout = Definitions().Build().Layout;
        var incomplete = Page(Panel(Text("")));
        Assert.True(layout.Accepts(incomplete, Routed));
        Assert.Contains("Body", layout.PublishError(incomplete, (_, _) => true));
        Assert.Contains("Too long", layout.PublishError(Page(Panel(Text("Over ten characters"))), (_, _) => true));
        Assert.Contains("published source", layout.PublishError(Page(Panel(Notice())), (_, _) => false));
        Assert.Null(layout.PublishError(Page(Panel(Notice())), (id, key) => id == 3 && key == "notice"));
    }

    [Fact]
    public void BodyAcceptsOnlyTheBlocksItsPageTypeAllows()
    {
        var layout = Built.Layout;
        var block = Text();
        var body = Body(block, Notice());
        var copy = JsonSerializer.Deserialize<Document>(JsonSerializer.Serialize(body))!;
        Assert.True(layout.Accepts(copy, Routed));
        Assert.Equal(body.Body.Select(b => b.Id), copy.Body.Select(b => b.Id));
        Assert.False(layout.Accepts(Body(Text()), Unrouted));
        Assert.False(layout.Accepts(Body(block, block), Routed));
        Assert.False(layout.Accepts(Body(Notice(), Notice()), Routed));
        Assert.False(layout.Accepts(Body(block with { Type = "unknown" }), Routed));
        Assert.False(layout.Accepts(Body(block with { Version = 2 }), Routed));
        Assert.False(layout.Accepts(Body(block with { Values = new Dictionary<string, string> { ["extra"] = "" } }), Routed));
        // An ID is unique across the body and every section on the page.
        Assert.False(layout.Accepts(Body(block) with { Sections = [Panel(block)] }, Routed));
        Assert.False(layout.Accepts(Body([.. Enumerable.Range(0, 51).Select(_ => Text())]), Routed));
        var strict = Definitions();
        strict.AllowBlocks("page", "shared");
        Assert.False(strict.Build().Layout.Accepts(Body(Text()), strict.Build().Get("page")));
    }

    [Fact]
    public void BodyBlocksAreCheckedBeforeSectionsWhenSavingAndPublishing()
    {
        var layout = Built.Layout;
        var page = Body(Text("")) with { Sections = [Panel(Text("Over ten characters"))] };
        Assert.Equal("Complete Blocks / 1 / Text / Body before publishing.", layout.PublishError(page, (_, _) => true));
        Assert.Contains("Too long", layout.PublishError(Body(Text("Over ten characters")), (_, _) => true));
        Assert.Contains("published source", layout.PublishError(Body(Notice()), (_, _) => false));
        Assert.Null(layout.PublishError(Body(Text(), Notice()), (_, _) => true));
    }

    [Fact]
    public void BlockRegistrationNeedsKnownWidgetsAndARoutedPage()
    {
        var cms = Definitions();
        Assert.Throws<ArgumentException>(() => cms.AllowBlocks("missing", "text"));
        Assert.Throws<ArgumentException>(() => cms.AllowBlocks("notice", "text"));
        Assert.Throws<ArgumentException>(() => cms.AllowBlocks("page"));
        Assert.Throws<ArgumentException>(() => cms.AllowBlocks("page", "text", "text"));
        cms.AllowBlocks("page", "text", "missing");
        Assert.Throws<InvalidOperationException>(() => cms.Build());
    }

    [Fact]
    public void RemovingAnAllowedBlockNeedsAMigration()
    {
        var manifest = Built.Manifest;
        var narrower = Definitions();
        narrower.AllowBlocks("page", "text");
        Assert.Throws<InvalidOperationException>(() => narrower.Build().CheckCompatibility(manifest));
        var wider = Definitions();
        wider.Widget("extra", "Extra", "ExtraView", [new("body", "Body", "General")]);
        wider.AllowBlocks("page", "text", "shared", "extra");
        wider.Build().CheckCompatibility(manifest);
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
