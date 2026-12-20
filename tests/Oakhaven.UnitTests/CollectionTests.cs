using Oakhaven.Core;

namespace Oakhaven.UnitTests;

public sealed class CollectionTests
{
    [Fact]
    public void DirectoryMustBindAKnownCollectionAndReserveChildPaths()
    {
        var cms = new PageDefinitionsBuilder();
        cms.DynamicPage("roster", "Directory", "players", "View");
        Assert.Throws<InvalidOperationException>(() => cms.Build());
        cms.Collection("players", "Players", [], record => record.Name);
        Assert.False(cms.Build().Get("roster").Allows("roster"));
        Assert.Throws<ArgumentException>(() => cms.Collection("Players", "Duplicate", [], r => r));
        cms.AllowChildren("roster", "roster");
        Assert.Throws<InvalidOperationException>(() => cms.Build());
    }

    [Fact]
    public void ChangingBindingsOrRemovingFieldsRequiresMigration()
    {
        static PageDefinitions Build(string key, params Field[] fields)
        {
            var cms = new PageDefinitionsBuilder();
            cms.Collection("players", "Players", fields, r => r);
            cms.Collection("teams", "Teams", [], r => r);
            cms.DynamicPage("roster", "Roster", key, "View");
            return cms.Build();
        }
        var field = new Field("position", "Position", "Squad");
        var manifest = Build("players", field).Manifest;
        Build("players", field with { Label = "Role" }).CheckCompatibility(manifest);
        Assert.Throws<InvalidOperationException>(() => Build("teams", field).CheckCompatibility(manifest));
        Assert.Throws<InvalidOperationException>(() => Build("players").CheckCompatibility(manifest));
    }
}
