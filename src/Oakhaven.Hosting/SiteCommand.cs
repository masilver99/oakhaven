namespace Oakhaven.Hosting;

/// <summary>
/// The maintenance command a site was started with, if any: <c>--manifest</c>, <c>--check-manifest</c>,
/// <c>--backup</c>, <c>--restore</c>, or an account command such as <c>--create-staff</c>.
/// </summary>
public sealed class SiteCommand
{
    private SiteCommand(string? name, string value, string[] hostArguments) =>
        (Name, Value, HostArguments) = (name, value, hostArguments);

    internal string? Name { get; }
    internal string Value { get; }

    /// <summary>The arguments to pass to <c>WebApplication.CreateBuilder</c>.</summary>
    public string[] HostArguments { get; }

    /// <summary>Null when the command is malformed. The usage is then on the error stream and the exit code is 2.</summary>
    public static SiteCommand? Parse(string[] args)
    {
        var name = args.FirstOrDefault(a => a == "--check-manifest" || SiteArchive.IsCommand(a) || SiteAccess.IsCommand(a));
        if (name == null)
            return args.Contains("--manifest")
                ? new("--manifest", "", args.Where(a => a != "--manifest").ToArray())
                : new(null, "", args);

        if (args.Length == 2 && args[0] == name && !string.IsNullOrWhiteSpace(args[1]) && !args[1].StartsWith("--") &&
            (!SiteAccess.IsCommand(name) || SiteAccess.ValidEmail(args[1])))
            return new(name, args[1], []);

        var value = name switch
        {
            "--check-manifest" => "<previous.json>",
            "--backup" => "<new.zip>",
            "--restore" => "<backup.zip>",
            _ => "<email address>"
        };
        Console.Error.WriteLine($"Usage: {AppDomain.CurrentDomain.FriendlyName} {name} {value}");
        Environment.ExitCode = 2;
        return null;
    }
}
