using Oakhaven.Core;

namespace Oakhaven.UnitTests;

public sealed class PageDefinitionTests
{
    [Fact]
    public void BuildFreezesPageAndFieldOrderAndKeepsSharedKeys()
    {
        var builder = new PageDefinitionsBuilder();
        Field[] fields = [new("name", "Full name", "Contact")];
        builder.Page("club.profile", "Profile", fields);
        var definitions = builder.Build();

        fields[0] = new("other", "Other", "Contact");
        builder.Page("other", "Other");
        var profile = Assert.Single(definitions.Pages);
        Assert.Equal(["title", "description", "name"], profile.Fields.Select(f => f.Key));
        Assert.True(profile.Fields[0].Required);
        Assert.Throws<InvalidOperationException>(() => definitions.Get("other"));
    }

    [Fact]
    public void DuplicateTypesAndFormKeysFailDuringRegistration()
    {
        var builder = new PageDefinitionsBuilder();
        builder.Page("standard", "Content");
        Assert.Throws<ArgumentException>(() => builder.Page("Standard", "Duplicate"));
        Assert.Throws<ArgumentException>(() => builder.Page("page", "Page", new Field("Title", "Other", "SEO")));
        Assert.Throws<ArgumentException>(() => builder.Page("page", "Page",
            new("name", "First", "One"), new("name", "Second", "Two")));
    }

    [Fact]
    public void UnsupportedInputsAndInvalidKeysFailBeforeStartup()
    {
        var builder = new PageDefinitionsBuilder();
        Assert.Throws<ArgumentException>(() => builder.Page("bad key", "Example"));
        Assert.Throws<ArgumentException>(() => builder.Page("page", "Page", new Field("bad", "Bad", "Test", "file")));
        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }
}
