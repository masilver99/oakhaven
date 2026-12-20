using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class StaffDirectory(SiteDb db, TimeProvider clock, ILogger<StaffDirectory>? log = null) : IStaffDirectory
{
    private DbSet<AccountRow<StaffAccount>> Staff => db.Set<AccountRow<StaffAccount>>();
    private DbSet<InvitationRow> Invites => db.Set<InvitationRow>();
    private long Now => clock.GetUtcNow().ToUnixTimeSeconds();

    private static string? Encode(StaffScope? scope) => scope == null ? null : JsonSerializer.Serialize(scope);
    private static StaffScope? Decode(string? json) => json == null ? null :
        JsonSerializer.Deserialize<StaffScope>(json) is { IsValid: true } scope ? scope :
        throw new InvalidDataException("Invalid staff scope.");

    private static IQueryable<StaffEntry> Entries(IQueryable<AccountRow<StaffAccount>> query) =>
        query.Select(a => new StaffEntry(new(a.Id), a.Email, a.Role, a.Active, Decode(a.ScopeJson)));

    public StaffEntry? Current(AccountId<StaffAccount> id, Guid stamp) =>
        Entries(Staff.Where(a => a.Id == id.Value && a.Active && a.Stamp == stamp)).SingleOrDefault();

    public IReadOnlyList<StaffEntry> Accounts() => Entries(Staff.OrderBy(a => a.Email)).ToList();

    private IQueryable<AccountRow<StaffAccount>> Admins =>
        Staff.Where(a => a.Active && a.Role == StaffRole.Administrator);

    private IQueryable<InvitationRow> Open()
    {
        var now = Now;
        var admins = Admins;
        return Invites.AsNoTracking().Where(i => i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now &&
            admins.Any(a => a.Id == i.Issuer && a.Stamp == i.IssuerStamp));
    }

    public IReadOnlyList<StaffInvite> Invitations() => Open().OrderBy(i => i.Email)
        .Select(i => new StaffInvite(i.Id, i.Email, i.Role, i.ExpiresAt, Decode(i.ScopeJson))).ToList();

    public StaffInvite? Pending(Guid invitation) => Open().Where(i => i.Id == invitation)
        .Select(i => new StaffInvite(i.Id, i.Email, i.Role, i.ExpiresAt, Decode(i.ScopeJson))).SingleOrDefault();

    public StaffInvite? Invite(AccountId<StaffAccount> administrator, string email, StaffRole role, StaffScope? scope = null)
    {
        if (scope != null && (!scope.IsValid || role == StaffRole.Administrator)) return null;
        using var transaction = db.Database.BeginTransaction(IsolationLevel.Serializable);
        var normalized = email.Trim().ToUpperInvariant();
        if (!Enum.IsDefined(role) || normalized.Length is 0 or > 254 ||
            Admins.AsNoTracking().SingleOrDefault(a => a.Id == administrator.Value) is not { } issuer ||
            Staff.Any(a => a.Email == normalized)) return null;

        var row = Invites.SingleOrDefault(i => i.Email == normalized);
        if (row == null)
        {
            row = new InvitationRow { Email = normalized };
            Invites.Add(row);
        }
        else if (row.AcceptedAt != null) return null;
        row.Id = Guid.NewGuid();
        row.Issuer = issuer.Id;
        row.IssuerStamp = issuer.Stamp;
        row.Role = role;
        row.ScopeJson = Encode(scope);
        row.IssuedAt = Now;
        row.ExpiresAt = row.IssuedAt + 86400;
        row.RevokedAt = null;
        db.Audit(issuer.Id, $"Invited {role}", row.Id.ToString());
        db.SaveChanges();
        transaction.Commit();
        db.Entry(row).State = EntityState.Detached;
        log?.LogInformation("Staff {Actor} issued invitation {Invitation} for {Role}", issuer.Id, row.Id, role);
        return new(row.Id, normalized, role, row.ExpiresAt, scope);
    }

    public bool Revoke(AccountId<StaffAccount> administrator, Guid invitation)
    {
        using var transaction = db.Database.BeginTransaction();
        if (!Admins.Any(a => a.Id == administrator.Value)) return false;
        var now = Now;
        var revoked = Invites.Where(i => i.Id == invitation && i.AcceptedAt == null && i.RevokedAt == null)
            .ExecuteUpdate(set => set.SetProperty(i => i.RevokedAt, now)) == 1;
        if (revoked) log?.LogInformation("Staff {Actor} revoked invitation {Invitation}", administrator.Value, invitation);
        if (revoked)
        {
            db.Audit(administrator.Value, "Invitation revoked", invitation.ToString());
            db.SaveChanges();
            transaction.Commit();
        }
        return revoked;
    }

    public bool Accept(Guid invitation, string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        using var transaction = db.Database.BeginTransaction();
        var now = Now;
        if (Pending(invitation) is not { } invite || !Enum.IsDefined(invite.Role) ||
            Open().Where(i => i.Id == invitation).ExecuteUpdate(set => set.SetProperty(i => i.AcceptedAt, now)) != 1)
            return false;
        var id = Guid.NewGuid();
        db.Audit(id, "Invitation accepted", invitation.ToString());
        Staff.Add(new AccountRow<StaffAccount>
        {
            Id = id, Email = invite.Email, PasswordHash = passwordHash,
            Role = invite.Role, ScopeJson = Encode(invite.Scope), Stamp = Guid.NewGuid(), Active = true
        });
        db.SaveChanges();
        transaction.Commit();
        log?.LogInformation("Staff {Account} accepted invitation {Invitation} for {Role}", id, invitation, invite.Role);
        return true;
    }

    public bool Change(AccountId<StaffAccount> administrator, AccountId<StaffAccount> target, StaffRole role, bool active, StaffScope? scope)
    {
        if (!Enum.IsDefined(role) || scope != null && (!scope.IsValid || role == StaffRole.Administrator)) return false;
        var json = Encode(scope);
        using var transaction = db.Database.BeginTransaction(IsolationLevel.Serializable);
        if (!Admins.Any(a => a.Id == administrator.Value)) return false;
        if (!Update(db, target.Value, role, active, json))
            return Staff.Any(a => a.Id == target.Value && a.Role == role && a.Active == active && a.ScopeJson == json);
        db.Audit(administrator.Value, $"Access changed · {role} · {(active ? "active" : "suspended")}",
            $"{target.Value} · {json ?? "whole site"}");
        db.SaveChanges();
        transaction.Commit();
        log?.LogInformation("Staff {Actor} changed staff {Account} to {Role} with active status {Active} and scope {Scope}",
            administrator.Value, target.Value, role, active, json ?? "site");
        return true;
    }

    internal static bool SuspendFromConsole(SiteDb db, string email)
    {
        using var transaction = db.Database.BeginTransaction(IsolationLevel.Serializable);
        var user = db.Set<AccountRow<StaffAccount>>().AsNoTracking().SingleOrDefault(a => a.Email == email && a.Active);
        if (user == null || !Update(db, user.Id, user.Role, false, user.ScopeJson)) return false;
        db.Audit(null, "Console suspension", user.Id.ToString());
        db.SaveChanges();
        transaction.Commit();
        return true;
    }

    private static bool Update(SiteDb db, Guid id, StaffRole role, bool active, string? json)
    {
        var accounts = db.Set<AccountRow<StaffAccount>>();
        if ((!active || role != StaffRole.Administrator) &&
            !accounts.Any(a => a.Id != id && a.Role == StaffRole.Administrator && a.Active)) return false;
        var stamp = Guid.NewGuid();
        return accounts.Where(a => a.Id == id && (a.Role != role || a.Active != active || a.ScopeJson != json))
            .ExecuteUpdate(set => set.SetProperty(a => a.Role, role).SetProperty(a => a.Active, active)
                .SetProperty(a => a.ScopeJson, json).SetProperty(a => a.Stamp, stamp)) == 1;
    }
}
