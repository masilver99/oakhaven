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
