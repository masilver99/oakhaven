using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Hosting;

namespace Oakhaven.IntegrationTests;

public sealed class HostingTests
{
    private static AccountLinks Links(string? url) => new(new ConfigurationBuilder()
        .AddInMemoryCollection([new("Oakhaven:PublicUrl", url), new("Oakhaven:Port", "5190")]).Build());

    [Theory]
    [InlineData(null, "http://127.0.0.1:5190")]
    [InlineData("https://www.example.test", "https://www.example.test")]
    [InlineData("https://www.example.test:8443/", "https://www.example.test:8443")]
    [InlineData("http://localhost:5200", "http://localhost:5200")]
    public void Account_links_use_the_configured_origin(string? url, string origin) =>
        Assert.Equal(origin + "/admin/accept?code=abc", Links(url).To("/admin/accept", "abc"));

    [Theory]
    [InlineData("www.example.test")]
    [InlineData("http://www.example.test")]
    [InlineData("https://www.example.test/site")]
    [InlineData("https://www.example.test/?a=b")]
    [InlineData("https://user@www.example.test")]
    [InlineData("ftp://www.example.test")]
    public void An_unsafe_public_address_stops_startup(string url) =>
        Assert.Throws<InvalidOperationException>(() => Links(url));

    [Fact]
    public void Authenticator_secrets_survive_moving_the_site_to_another_folder()
    {
        var root = Directory.CreateTempSubdirectory("oakhaven-move-").FullName;
        try
        {
            StaffTokens Site(string folder)
            {
                var builder = WebApplication.CreateBuilder(new WebApplicationOptions
                    { ContentRootPath = Directory.CreateDirectory(Path.Combine(root, folder)).FullName });
                builder.AddOakhavenHosting(Path.Combine(root, "data"));
                return ActivatorUtilities.CreateInstance<StaffTokens>(builder.Services.BuildServiceProvider());
            }
            var id = Guid.NewGuid();
            var stored = Site("before").Protect(id, new("KEY", 1, ["hash"]));
            Assert.Equal("KEY", Site("after").Read(id, stored).Key);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Commands_keep_their_value_out_of_host_configuration()
    {
        Assert.Equal(["--urls", "http://127.0.0.1:1"], SiteCommand.Parse(["--urls", "http://127.0.0.1:1"])!.HostArguments);
        Assert.Null(SiteCommand.Parse([])!.Name);
        Assert.Equal(["--a=b"], SiteCommand.Parse(["--manifest", "--a=b"])!.HostArguments);

        var command = SiteCommand.Parse(["--create-staff", "editor@example.test"])!;
        Assert.Equal(("--create-staff", "editor@example.test"), (command.Name, command.Value));
        Assert.Empty(command.HostArguments);
    }

    [Fact]
    public void Malformed_commands_are_rejected()
    {
        var previous = Environment.ExitCode;
        try
        {
            string[][] malformed = [["--backup"], ["--backup", "--restore"], ["--restore", " "], ["x", "--backup"],
                ["--backup", "a.zip", "b.zip"], ["--create-staff", "not an address"], ["--check-manifest"]];
            foreach (var args in malformed)
            {
                Environment.ExitCode = 0;
                Assert.Null(SiteCommand.Parse(args));
                Assert.Equal(2, Environment.ExitCode);
            }
        }
        finally
        {
            Environment.ExitCode = previous;
        }
    }
}
