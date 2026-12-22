using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Oakhaven.Core;

namespace Oakhaven.Hosting;

internal static class VerificationMessage
{
    public static string Body(string email, string link) =>
        $"Finish creating your member account for {email}.\n\n{link}\n\n" +
        "This link expires in one hour. If you did not request it, ignore this message.";
}

public sealed class MemberVerification(IDataProtectionProvider provider, IMemberEnrollment enrollment,
    IAccountMail sender, AccountLinks links, ILogger<MemberVerification> logger)
{
    private readonly ITimeLimitedDataProtector protector = provider
        .CreateProtector("Oakhaven.Member.EmailVerification.v1").ToTimeLimitedDataProtector();

    public async Task RequestAsync(string email, CancellationToken cancellationToken)
    {
        if (enrollment.Request(email) is not { } pending) return;
        var token = protector.Protect(JsonSerializer.Serialize(pending), IMemberEnrollment.Lifetime);
        var link = links.To("/members/verify", token);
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
