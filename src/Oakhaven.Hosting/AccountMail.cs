using System.Net;
using System.Net.Mail;

namespace Oakhaven.Hosting;

/// <summary>Delivers invitations, verification and reset links. Register another implementation after AddOakhavenHosting to replace it.</summary>
public interface IAccountMail
{
    Task SendAsync(string email, string subject, string body, CancellationToken cancellationToken);
}

internal sealed class LocalAccountMail(string folder) : IAccountMail
{
    public async Task SendAsync(string email, string subject, string body, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(file, body, cancellationToken);
    }
}

internal sealed class SmtpAccountMail(IConfigurationSection config) : IAccountMail
{
    public async Task SendAsync(string email, string subject, string body, CancellationToken cancellationToken)
    {
        using var client = new SmtpClient(config["Host"]!, config.GetValue("Port", 587)) { EnableSsl = true };
        if (config["Username"] is { Length: > 0 } user)
            client.Credentials = new NetworkCredential(user, config["Password"]);
        using var message = new MailMessage(config["From"]!, email, subject, body);
        await client.SendMailAsync(message, cancellationToken);
    }
}
