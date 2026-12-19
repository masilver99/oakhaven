using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Oakhaven.AspNetCore;
using Oakhaven.Core;

namespace Oakhaven.IntegrationTests;

public sealed class FoundationTests
{
    private sealed class Module : IOakhavenModule
    {
        public string Key => "sample";
        public Version Version => new(1, 0);
        public IEnumerable<Type> RequiredServices => [typeof(TimeProvider)];
        public void Register(PageDefinitionsBuilder definitions, IServiceCollection services) =>
            definitions.Content("note", "Note", new Field("text", "Text", "General"));
    }

    [Fact]
    public void ModulesAreExplicitUniqueAndValidated()
    {
        static void Register(PageDefinitionsBuilder builder) => builder.Page("page", "Page");
        Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddOakhaven(Register, new Module(), new Module()));
        using var provider = new ServiceCollection().AddOakhaven(Register, new Module()).BuildServiceProvider();
        var catalog = provider.GetRequiredService<PageDefinitions>();
        Assert.Single(catalog.Pages);
        var note = catalog.Types.Single(t => t.Key == "note");
        Assert.Null(note.View);
        Assert.Equal("text", Assert.Single(note.Fields).Key);
        Assert.Contains("TimeProvider", Assert.Throws<InvalidOperationException>(provider.ValidateOakhaven).Message);
    }

    [Fact]
    public async Task ErrorsCorrelateWithoutDisclosingRequestOrExceptionData()
    {
        const string secret = "private-test-payload";
        using var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
        var logger = new Capture();
        var middleware = new RequestDiagnostics(_ => throw new InvalidOperationException(secret), logger);
        var context = new DefaultHttpContext { RequestServices = services, TraceIdentifier = "test-id" };
        context.Request.QueryString = new QueryString("?token=" + secret);
        context.Response.Body = new MemoryStream();
        await middleware.InvokeAsync(context);
        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body).ReadToEndAsync();
        Assert.Equal(500, context.Response.StatusCode);
        Assert.Equal("test-id", context.Response.Headers["X-Request-ID"].ToString());
        Assert.Contains("test-id", body);
        Assert.Contains("test-id", logger.Output);
        Assert.DoesNotContain(secret, logger.Output + body);
    }

    private sealed class Capture : ILogger<RequestDiagnostics>
    {
        public string Output { get; private set; } = "";
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error,
            Func<TState, Exception?, string> formatter) => Output += formatter(state, error) + error;
    }
}
