using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Core;
using Oakhaven.Persistence.EntityFrameworkCore;

namespace Oakhaven.IntegrationTests;

public sealed class MemberEnrollmentTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void ResendExpiryAndSuspensionInvalidateOldRequests()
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
        var enrollment = sp.GetRequiredService<IMemberEnrollment>();
        var members = sp.GetRequiredService<IAccountDirectory<MemberAccount>>();
        const string email = "person@example.test";
        var first = enrollment.Request(email)!.Value;
        Assert.Null(enrollment.Request(email.ToUpperInvariant()));
        clock.Now += IMemberEnrollment.ResendDelay;
        var second = enrollment.Request(email)!.Value;
        Assert.Equal(first.Id, second.Id);
        Assert.False(enrollment.Activate(first, "hash"));
        Assert.True(enrollment.IsPending(second));
        clock.Now += IMemberEnrollment.Lifetime;
        Assert.False(enrollment.Activate(second, "hash"));
        var third = enrollment.Request(email)!.Value;
        Assert.True(members.Suspend(email));
        Assert.False(enrollment.Activate(third, "hash"));
        Assert.Null(enrollment.Request(email));
        Assert.False(members.Find(email)!.Active);
    }
}
