using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Oakhaven.Core;

namespace Oakhaven.Web;

public interface IAccountMail
{
    Task SendAsync(string email, string subject, string body, CancellationToken cancellationToken);
}

internal sealed class LocalVerificationSender(string folder) : IAccountMail
{
    public async Task SendAsync(string email, string subject, string body, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(file, body, cancellationToken);
    }
}

internal sealed class SmtpVerificationSender(IConfigurationSection config) : IAccountMail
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

internal static class VerificationMessage
{
    public static string Body(string email, Uri link) =>
        $"Finish creating your member account for {email}.\n\n{link.AbsoluteUri}\n\n" +
        "This link expires in one hour. If you did not request it, ignore this message.";
}

public sealed class MemberVerification(IDataProtectionProvider provider, IMemberEnrollment enrollment,
    IAccountMail sender, IConfiguration configuration, ILogger<MemberVerification> logger)
{
    private readonly ITimeLimitedDataProtector protector = provider
        .CreateProtector("Oakhaven.Member.EmailVerification.v1").ToTimeLimitedDataProtector();

    public async Task RequestAsync(string email, CancellationToken cancellationToken)
    {
        if (enrollment.Request(email) is not { } pending) return;
        var token = protector.Protect(JsonSerializer.Serialize(pending), IMemberEnrollment.Lifetime);
        // Use the configured loopback origin, never the request's Host header.
        var port = configuration.GetValue("Oakhaven:Port", 5188);
        var link = new Uri($"http://127.0.0.1:{port}/members/verify?code={token}");
        try { await sender.SendAsync(email, "Verify your member email", VerificationMessage.Body(email, link), cancellationToken); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError("Member verification delivery failed ({ErrorType})", ex.GetType().Name);
        }
    }

    public PendingMember? Resolve(string? code)
    {
        if (code is not { Length: > 0 and <= 2048 }) return null;
        try
        {
            var pending = JsonSerializer.Deserialize<PendingMember>(protector.Unprotect(code));
            return enrollment.IsPending(pending) ? pending : null;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException)
        {
            return null;
        }
    }
}
