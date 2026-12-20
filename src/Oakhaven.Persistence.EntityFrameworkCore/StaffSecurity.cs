using Microsoft.EntityFrameworkCore;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class StaffSecurity(SiteDb db) : IStaffSecurity
{
    private IQueryable<AccountRow<StaffAccount>> Active(Guid id, Guid stamp) =>
        db.Set<AccountRow<StaffAccount>>().Where(a => a.Id == id && a.Active && a.Stamp == stamp);

    public StaffFactor? Read(Guid id, Guid stamp) =>
        Active(id, stamp).Select(a => new StaffFactor(a.Factor, a.FactorVersion)).SingleOrDefault();

    public Guid? Verify(Guid id, Guid stamp, Guid? version, string protectedData, bool enrolling, bool backup)
    {
        using var transaction = db.Database.BeginTransaction();
        var next = enrolling ? Guid.NewGuid() : stamp;
        var newVersion = Guid.NewGuid();
        if (Active(id, stamp).Where(a => a.FactorVersion == version)
            .ExecuteUpdate(set => set.SetProperty(a => a.Factor, protectedData)
                .SetProperty(a => a.FactorVersion, newVersion).SetProperty(a => a.Stamp, next)) != 1)
            return null;
        if (enrolling) db.Audit(id, version == null ? "Authenticator enrolled" : "Authenticator replaced", id.ToString());
        Record(id, backup ? "Backup code sign-in" : "Staff sign-in", id.ToString());
        transaction.Commit();
        return next;
    }

    public bool ResetPassword(Guid id, Guid stamp, string passwordHash)
    {
        using var transaction = db.Database.BeginTransaction();
        var next = Guid.NewGuid();
        if (Active(id, stamp).ExecuteUpdate(set => set.SetProperty(a => a.PasswordHash, passwordHash)
            .SetProperty(a => a.Stamp, next)) != 1) return false;
        Record(id, "Staff password reset", id.ToString());
        transaction.Commit();
        return true;
    }

    public void Record(Guid? actor, string action, string target)
    {
        db.Audit(actor, action, target);
        db.SaveChanges();
    }

    public IReadOnlyList<AuditEntry> History(long? before) => db.Set<StaffEvent>()
        .Where(e => before == null || e.Id < before).OrderByDescending(e => e.Id).Take(51)
        .Select(e => new AuditEntry(e.Id, e.Time, e.Actor, e.Action, e.Target)).ToList();
}

internal static class StaffHistory
{
    internal static void Audit(this SiteDb db, Guid? actor, string action, string target) =>
        db.Add(new StaffEvent { Time = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Actor = actor,
            Action = action, Target = target });
}
