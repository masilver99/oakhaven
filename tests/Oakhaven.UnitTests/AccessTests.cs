using Oakhaven.Core;

namespace Oakhaven.UnitTests;

public sealed class AccessTests
{
    private static PageDefinitions Build(Action<PageDefinitionsBuilder>? extra = null)
    {
        var cms = new PageDefinitionsBuilder();
        cms.Page("page", "Page");
        cms.MemberGroup("coaches", "Coaches");
        cms.MemberGroup("parents", "Parents");
        extra?.Invoke(cms);
        return cms.Build();
    }

    [Fact]
    public void EveryAncestorRuleMustPass()
    {
        var access = AccessRequirement.Public.And(new([])).And(new(["coaches", "parents"])).And(null);
        Assert.False(access.Allows(null));
        Assert.False(access.Allows(new HashSet<string>()));
        Assert.True(access.Allows(new HashSet<string> { "parents" }));
        Assert.False(access.And(new(["coaches"])).Allows(new HashSet<string> { "parents" }));
        Assert.True(AccessRequirement.Public.Allows(null));
        Assert.Equal("Members in Coaches or Parents", access.Describe(Build().MemberGroups));
        Assert.Equal("Signed-in members", AccessRequirement.Public.And(new([])).Describe([]));
    }

    [Fact]
    public void RulesNameRegisteredGroupsOnly()
    {
        var definitions = Build();
        Assert.True(definitions.IsValidAccess(null));
        Assert.True(definitions.IsValidAccess(new(["coaches"])));
        Assert.False(definitions.IsValidAccess(new(["admins"])));
        Assert.False(definitions.IsValidAccess(new(["coaches", "coaches"])));
        var doc = new Document(new Dictionary<string, string>(), [], Access: new(["coaches", "coaches"]));
        Assert.False(doc.HasValidStructure());
    }

    [Fact]
    public void ReservedRoutesCoverHostAndAppMounts()
    {
        var definitions = Build(cms => cms.ReserveRoute("/members/planner"));
        Assert.True(definitions.IsReserved("/admin"));
        Assert.True(definitions.IsReserved("/MEMBERS/planner/practices"));
        Assert.False(definitions.IsReserved("/membership"));
        Assert.Throws<ArgumentException>(() => new PageDefinitionsBuilder().ReserveRoute("/Bad/"));
        Assert.Throws<ArgumentException>(() => Build(cms => cms.MemberGroup("coaches", "Trainers")));
    }

    [Fact]
    public void RemovingAGroupRequiresMigration()
    {
        var baseline = Build().Manifest;
        var cms = new PageDefinitionsBuilder();
        cms.Page("page", "Page");
        cms.MemberGroup("coaches", "Coaches");
        var error = Assert.Throws<InvalidOperationException>(() => cms.Build().CheckCompatibility(baseline));
        Assert.Contains("parents", error.Message);
        Build(c => c.MemberGroup("volunteers", "Volunteers")).CheckCompatibility(baseline);
    }
}
