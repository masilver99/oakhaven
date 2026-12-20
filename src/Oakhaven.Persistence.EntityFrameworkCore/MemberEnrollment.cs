using Microsoft.EntityFrameworkCore;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class MemberEnrollment(SiteDb db, TimeProvider clock) : IMemberEnrollment
{
    private DbSet<AccountRow<MemberAccount>> Members => db.Set<AccountRow<MemberAccount>>();

    public PendingMember? Request(string email)
    {
        var normalized = email.Trim().ToUpperInvariant();
        var now = clock.GetUtcNow();
        var issued = now.ToUnixTimeSeconds();
        var cutoff = (now - IMemberEnrollment.ResendDelay).ToUnixTimeSeconds();
        var stamp = Guid.NewGuid();
        var existing = Members.AsNoTracking().Where(m => m.Email == normalized)
            .Select(m => (Guid?)m.Id).SingleOrDefault();
        if (existing is Guid id)
        {
            // The nullable timestamp distinguishes pending from suspended accounts.
            var updated = Members.Where(m => m.Id == id && !m.Active && m.VerificationRequestedAt <= cutoff)
                .ExecuteUpdate(set => set.SetProperty(m => m.Stamp, stamp)
                    .SetProperty(m => m.VerificationRequestedAt, issued));
            return updated == 1 ? new(new(id), stamp) : null;
        }

        var pending = new AccountRow<MemberAccount>
        {
            Id = Guid.NewGuid(), Email = normalized, Stamp = stamp, PasswordHash = "",
            Active = false, VerificationRequestedAt = issued
        };
        Members.Add(pending);
        try { db.SaveChanges(); }
        catch (DbUpdateException)
        {
            db.Entry(pending).State = EntityState.Detached;
            if (Members.Any(m => m.Email == normalized)) return null;
            throw;
        }
        return new(new(pending.Id), stamp);
    }

    private IQueryable<AccountRow<MemberAccount>> Pending(PendingMember member)
    {
        var cutoff = (clock.GetUtcNow() - IMemberEnrollment.Lifetime).ToUnixTimeSeconds();
        return Members.Where(m => m.Id == member.Id.Value && m.Stamp == member.Stamp &&
            !m.Active && m.VerificationRequestedAt > cutoff);
    }

    public bool IsPending(PendingMember member) => Pending(member).Any();

    public bool Activate(PendingMember member, string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        var stamp = Guid.NewGuid();
        // A single conditional update consumes the request, even with concurrent submissions.
        return Pending(member).ExecuteUpdate(set => set.SetProperty(m => m.Active, true)
            .SetProperty(m => m.PasswordHash, passwordHash)
            .SetProperty(m => m.VerificationRequestedAt, (long?)null)
            .SetProperty(m => m.Stamp, stamp)) == 1;
    }

    public bool ResetPassword(AccountId<MemberAccount> id, Guid stamp, string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        using var transaction = db.Database.BeginTransaction();
        if (Members.Where(m => m.Id == id.Value && m.Stamp == stamp && m.Active)
                .ExecuteUpdate(set => set.SetProperty(m => m.PasswordHash, passwordHash)
                    .SetProperty(m => m.Stamp, Guid.NewGuid())) != 1) return false;
        db.Audit(null, "Member password reset", $"Member {id.Value}");
        db.SaveChanges();
        transaction.Commit();
        return true;
    }
}
