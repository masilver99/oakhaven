using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Oakhaven.Core;

namespace Oakhaven.Web;

public sealed class StaffInvitations(IDataProtectionProvider provider, IStaffDirectory directory,
    IAccountMail mail, IConfiguration configuration, ILogger<StaffInvitations> logger)
{
    private readonly ITimeLimitedDataProtector protector = provider
        .CreateProtector("Oakhaven.Staff.Invitation.v1").ToTimeLimitedDataProtector();

    public async Task<string?> SendAsync(AccountId<StaffAccount> administrator, string email, StaffRole role, StaffScope? scope,
        CancellationToken cancellationToken)
    {
        var invite = directory.Invite(administrator, email, role, scope);
        if (invite == null) return "This address already has a staff account or is unavailable.";
        var token = protector.Protect(invite.Id.ToString(), DateTimeOffset.FromUnixTimeSeconds(invite.ExpiresAt));
        var port = configuration.GetValue("Oakhaven:Port", 5188);
        var link = $"http://127.0.0.1:{port}/admin/accept?code={token}";
        try
        {
            await mail.SendAsync(email, "Oakhaven staff invitation",
                $"You are invited to Oakhaven as {role} for {email}.\n\n{link}\n\nThis invitation expires in 24 hours.",
                cancellationToken);
            return null;
        }
        catch (Exception error)
        {
            directory.Revoke(administrator, invite.Id);
            if (error is OperationCanceledException) throw;
            logger.LogError("Staff invitation delivery failed ({ErrorType})", error.GetType().Name);
            return "The invitation could not be delivered. Check the mail configuration and try again.";
        }
    }

    public StaffInvite? Resolve(string? code)
    {
        if (code is not { Length: > 0 and <= 2048 }) return null;
        try { return Guid.TryParse(protector.Unprotect(code), out var id) ? directory.Pending(id) : null; }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return null; }
    }
}
