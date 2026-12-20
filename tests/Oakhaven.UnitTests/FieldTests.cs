using Oakhaven.Core;

namespace Oakhaven.UnitTests;

public sealed class FieldTests
{
    [Theory]
    [InlineData("date", "2028-02-29", "2027-02-29")]
    [InlineData("time", "00:00", "24:00")]
    [InlineData("integer", "0", "1.5")]
    [InlineData("integer", "-1", "9223372036854775808")]
    [InlineData("decimal", "12345678901234567890123456.78", "123456789012345678901234567.89")]
    [InlineData("decimal", "-0.01", "1e4")]
    [InlineData("decimal", "0.00", "1,50")]
    [InlineData("boolean", "false", "0")]
    [InlineData("url", "https://example.org/news?q=1", "javascript:alert(1)")]
    public void FormatsAllowIncompleteDraftsAndCheckSubmittedValues(string input, string valid, string invalid)
    {
        var field = new Field("key", "Label", "General", input, Required: true);
        Assert.Null(field.ValueError(""));
        Assert.Null(field.ValueError(valid));
        Assert.NotNull(field.ValueError(invalid));
    }

    [Fact]
    public void DecimalBoundsAreInclusiveAndScaleIsCheckedWithoutRounding()
    {
        var price = new Field("price", "Price", "Tickets", "decimal", Minimum: 0, Maximum: 20, Scale: 2);
        Assert.Null(price.ValueError("0.00"));
        Assert.Null(price.ValueError("20.00"));
        Assert.NotNull(price.ValueError("-0.01"));
        Assert.NotNull(price.ValueError("20.01"));
        Assert.NotNull(price.ValueError("1.001"));
    }

    [Fact]
    public void GroupFreezesOptionsAndCanBeSharedAcrossOwners()
    {
        FieldOption[] options = [new("left", "Left foot")];
        var group = new PropertyGroup("Profile", new Field("foot", "Foot", Input: "choice", Options: options));
        options[0] = new("right", "Right foot");
        var cms = new PageDefinitionsBuilder();
        cms.Page("player", "Player", [..group.Fields]);
        cms.Content("person", "Person", [..group.Fields]);
        cms.Widget("card", "Card", "CardView", [..group.Fields]);
        var definitions = cms.Build();
        foreach (var field in definitions.Types.SelectMany(t => t.Fields).Where(f => f.Key == "foot")
                     .Concat(definitions.Layout.Widgets.Single().Fields))
        {
            Assert.Equal("Profile", field.Group);
            Assert.Null(field.ValueError("left"));
            Assert.NotNull(field.ValueError("Left foot"));
            Assert.NotNull(field.ValueError("right"));
        }
        Assert.Throws<ArgumentException>(() => cms.Page("duplicate", "Duplicate", [..group.Fields, ..group.Fields]));
    }

    [Fact]
    public void ManifestAllowsRelabelingButProtectsOptionIdsAndExistingNumericRange()
    {
        static PageDefinitions Build(string label, string key, int minimum)
        {
            var cms = new PageDefinitionsBuilder();
            cms.Page("page", "Page", new("count", "Count", label, "integer", Minimum: minimum),
                new("status", label, label, "choice", Options: [new(key, label)]));
            return cms.Build();
        }

        var manifest = Build("Original", "open", 0).Manifest;
        Build("New", "open", -1).CheckCompatibility(manifest);
        Assert.Throws<InvalidOperationException>(() => Build("New", "closed", 0).CheckCompatibility(manifest));
        Assert.Throws<InvalidOperationException>(() => Build("New", "open", 1).CheckCompatibility(manifest));
    }

    [Fact]
    public void OriginalVersionOneFieldsRemainCompatible()
    {
        var cms = new PageDefinitionsBuilder();
        cms.Page("page", "Page", new Field("choice", "Choice", "New", "boolean"));
        cms.Build().CheckCompatibility("""
            {"Version":1,"Types":[{"Key":"page","Label":"Page","View":"Page","Fields":[
                {"Key":"title","Label":"Title","Group":"Page","Input":"text","Required":true},
                {"Key":"description","Label":"Summary","Group":"SEO","Input":"textarea","Required":false}
            ]}]}
            """);
    }

    [Fact]
    public void InvalidFieldContractsFailDuringRegistration()
    {
        var cms = new PageDefinitionsBuilder();
        void Register(Field field) => cms.Page("page", "Page", field);
        Assert.Throws<ArgumentException>(() => Register(new("x", "X", "G", "choice")));
        Assert.Throws<ArgumentException>(() => Register(new("x", "X", "G", "choice",
            Options: [new("a", "A"), new("A", "B")])));
        Assert.Throws<ArgumentException>(() => Register(new("x", "X", "G", "decimal", Scale: 29)));
        Assert.Throws<ArgumentException>(() => Register(new("x", "X", "G", "integer", Minimum: 2, Maximum: 1)));
        Assert.Throws<ArgumentException>(() => Register(new("x", "X", "G", "text", Minimum: 0)));
    }
}
