using System.Text.Json;
using Oakhaven.Core;

namespace Oakhaven.UnitTests;

public sealed class StructuredFieldTests
{
    private static readonly Field Links = new("links", "Links", "Navigation", "repeater", Required: true,
        Children: [new("target", "Target", Input: "link", Required: true)], MaxRows: 2);

    private static FieldRow Row(string target) =>
        new(Guid.NewGuid(), new Dictionary<string, string> { ["target"] = target });

    private static string Encode(params FieldRow[] rows) => JsonSerializer.Serialize(rows);

    [Fact]
    public void StableRowsCanMoveAndIncompleteRowsCanBeDrafted()
    {
        var first = Row("page:3");
        var second = Row("https://example.org");
        var json = Encode(second, first);
        Assert.Equal(first.Id, Field.Rows(json)[1].Id);
        Assert.Null(Links.ValueError(json, true, (id, type) => id == 3 && type == null));
        Assert.NotNull(Links.ValueError(json, true, (_, _) => false));
        Assert.Null(Links.ValueError(Encode(Row(""))));
        Assert.Contains("Row 1", Links.ValueError(Encode(Row("")), true));
        Assert.NotNull(Links.ValueError("[]", true));
    }

    [Fact]
    public void RejectsInvalidShapesUnknownKeysAndOverCapacityGroups()
    {
        var row = Row("page:1");
        foreach (var invalid in new[] { "null", "{}", "[null]", "[{}]", "[", Encode(row, row),
            Encode(row with { Id = Guid.Empty }), Encode(row, Row("page:2"), Row("page:3")),
            Encode(row with { Values = new Dictionary<string, string> { ["other"] = "x" } }),
            Encode(Row("javascript:alert(1)")), Encode(Row("page:0")), Encode(Row("page:01")) })
            Assert.NotNull(Links.ValueError(invalid));
    }

    [Fact]
    public void NestedReferencesUseDeclaredTargetAndRejectMissingTypes()
    {
        var reference = new Field("item", "Item", Input: "reference", TargetType: "notice");
        var group = Links with { Children = [reference] };
        var json = Encode(new FieldRow(Guid.NewGuid(), new Dictionary<string, string> { ["item"] = "4" }));
        Assert.Null(group.ValueError(json, true, (id, type) => id == 4 && type == "notice"));
        Assert.NotNull(group.ValueError(json, true, (_, _) => false));
        var builder = new PageDefinitionsBuilder();
        builder.Page("page", "Page", group);
        Assert.Throws<InvalidOperationException>(() => builder.Build());
        builder.Content("notice", "Notice");
        builder.Build();
    }

    [Fact]
    public void NestedContractsProtectExistingValues()
    {
        static PageDefinitions Build(Field field)
        {
            var builder = new PageDefinitionsBuilder();
            builder.Page("page", "Page", field);
            return builder.Build();
        }
        var manifest = Build(Links).Manifest;
        Build(Links with { Children = [..Links.Children!, new("label", "Label")] }).CheckCompatibility(manifest);
        Assert.Throws<InvalidOperationException>(() => Build(Links with { MaxRows = 1 }).CheckCompatibility(manifest));
        Assert.Throws<InvalidOperationException>(() =>
            Build(Links with { Children = [new("target", "Target")] }).CheckCompatibility(manifest));
    }
}
