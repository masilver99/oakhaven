using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Core;
using Oakhaven.Persistence.EntityFrameworkCore;

namespace Oakhaven.IntegrationTests;

public sealed class StaffInvitationTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void ReplacementAndExpiryInvalidateInvitations()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var clock = new Clock();
        using var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(clock)
            .AddOakhavenEntityFramework("Sqlite", (options, _) => options.UseSqlite(connection))
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        sp.GetRequiredService<SiteDb>().Database.EnsureCreated();
        var accounts = sp.GetRequiredService<IAccountDirectory<StaffAccount>>();
        var team = sp.GetRequiredService<IStaffDirectory>();
        Assert.True(accounts.Create("owner@example.test", "hash"));
        var owner = Assert.Single(team.Accounts());
        var original = team.Invite(owner.Id, "person@example.test", StaffRole.Administrator)!;
        var next = team.Invite(owner.Id, "PERSON@example.test", StaffRole.Editor)!;
        Assert.False(team.Accept(original.Id, "hash"));
        Assert.Equal(next, team.Pending(next.Id));
        clock.Now += TimeSpan.FromHours(24);
        Assert.Null(team.Pending(next.Id));
        Assert.False(team.Accept(next.Id, "hash"));
        Assert.Single(team.Accounts());
    }
}
