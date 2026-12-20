using Oakhaven.Core;

namespace Oakhaven.UnitTests;

public sealed class ManifestTests
{
    [Fact]
    public void LabelsAndOptionalFieldsCanChangeWithoutMigrating()
    {
        var first = new PageDefinitionsBuilder();
        first.Page("page", "Old");
        var next = new PageDefinitionsBuilder();
        next.Page("page", "New", new Field("extra", "Extra", "General"));
        next.Build().CheckCompatibility(first.Build().Manifest);
        Assert.Throws<InvalidOperationException>(() => first.Build().CheckCompatibility(next.Build().Manifest));
    }

    [Theory]
    [InlineData("date", false)]
    [InlineData("text", true)]
    public void IncompatibleChangesRequireMigration(string input, bool required)
    {
        var first = new PageDefinitionsBuilder();
        first.Page("page", "Page", new Field("extra", "Extra", "General"));
        var next = new PageDefinitionsBuilder();
        next.Page("page", "Page", new Field("extra", "Extra", "General", input, required));
        Assert.Throws<InvalidOperationException>(() => next.Build().CheckCompatibility(first.Build().Manifest));
    }

    [Fact]
    public void LayoutCompatibilityProtectsSlotsVersionsAllowedWidgetsAndLimits()
    {
        static PageDefinitions Build(string position = "top", int version = 1, int maximum = 3,
            int? widgetLimit = null, bool allowQuote = true)
        {
            var cms = new PageDefinitionsBuilder();
            cms.Page("page", "Page");
            cms.Position(position, "Top");
            cms.Widget("text", "Text", "TextView", [new("body", "Body", "Text")], maximum: widgetLimit);
            cms.Widget("quote", "Quote", "QuoteView", [new("body", "Body", "Text")]);
            cms.Section("panel", "Panel", "PanelView", allowQuote ? ["text", "quote"] : ["text"], maximum, version);
            return cms.Build();
        }

        var previous = Build().Manifest;
        Build(maximum: 4).CheckCompatibility(previous);
        Assert.Throws<InvalidOperationException>(() => Build(position: "bottom").CheckCompatibility(previous));
        Assert.Throws<InvalidOperationException>(() => Build(version: 2).CheckCompatibility(previous));
        Assert.Throws<InvalidOperationException>(() => Build(maximum: 2).CheckCompatibility(previous));
        Assert.Throws<InvalidOperationException>(() => Build(widgetLimit: 1).CheckCompatibility(previous));
        Assert.Throws<InvalidOperationException>(() => Build(allowQuote: false).CheckCompatibility(previous));
    }

    [Fact]
    public void ChildRulesRequireKnownDefinitions()
    {
        var builder = new PageDefinitionsBuilder();
        builder.Page("root", "Root");
        builder.AllowChildren("root", "child");
        Assert.Throws<InvalidOperationException>(() => builder.Build());
        builder.Page("child", "Child");
        var root = builder.Build().Get("root");
        Assert.True(root.Allows("child"));
        Assert.False(root.Allows("root"));
    }
}
