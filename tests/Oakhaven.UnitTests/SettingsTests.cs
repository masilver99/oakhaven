using Oakhaven.Core;

namespace Oakhaven.UnitTests;

public sealed class SettingsTests
{
    [Fact]
    public void DefaultsAreFrozenAndExcludedFromManifest()
    {
        var cms = new PageDefinitionsBuilder();
        cms.Page("page", "Page");
        var defaults = new Dictionary<string, string> { ["name"] = "Deployment value" };
        void Register(string key) => cms.Settings(key, "Identity", "edit",
            [new("name", "Name", "General", Required: true)], defaults, values => values["name"]);
        Register("identity");
        Assert.Throws<ArgumentException>(() => Register("Identity"));
        defaults.Clear();
        Assert.Throws<ArgumentException>(() => Register("invalid"));
        var definitions = cms.Build();
        Assert.Equal("Deployment value", Assert.Single(definitions.Settings).Defaults["name"]);
        Assert.DoesNotContain("Deployment value", definitions.Manifest);
        var removed = new PageDefinitionsBuilder();
        removed.Page("page", "Page");
        Assert.Throws<InvalidOperationException>(() => removed.Build().CheckCompatibility(definitions.Manifest));
    }
}
