using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class GroupGrantRow
{
    public Guid MemberId { get; set; }
    public required string GroupKey { get; set; }
    public long? ExpiresAt { get; set; }

    internal static void Configure(ModelBuilder model)
    {
        var grants = model.Entity<GroupGrantRow>();
        grants.ToTable("MemberGroupGrants");
        grants.HasKey(g => new { g.MemberId, g.GroupKey });
        grants.Property(g => g.GroupKey).HasMaxLength(64);
        grants.HasOne<AccountRow<MemberAccount>>().WithMany().HasForeignKey(g => g.MemberId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class MemberDirectory(SiteDb db, PageDefinitions definitions, TimeProvider clock,
    ILogger<MemberDirectory>? log = null) : IMemberDirectory
{
    private DbSet<AccountRow<MemberAccount>> Members => db.Set<AccountRow<MemberAccount>>();
    private DbSet<GroupGrantRow> Grants => db.Set<GroupGrantRow>();
    private long Now => clock.GetUtcNow().ToUnixTimeSeconds();

    private static MemberStatus Status(AccountRow<MemberAccount> row) =>
        row.Active ? MemberStatus.Active : row.VerificationRequestedAt != null ? MemberStatus.Pending : MemberStatus.Suspended;

    private IReadOnlyList<MemberEntry> Entries(IQueryable<AccountRow<MemberAccount>> query)
    {
        var rows = query.AsNoTracking().ToList();
        var ids = rows.Select(r => r.Id).ToList();
        var grants = Grants.AsNoTracking().Where(g => ids.Contains(g.MemberId)).ToList().ToLookup(g => g.MemberId);
        return rows.Select(r => new MemberEntry(new(r.Id), r.Email, Status(r),
            grants[r.Id].OrderBy(g => g.GroupKey, StringComparer.Ordinal)
                .Select(g => new MemberGrant(g.GroupKey, g.ExpiresAt)).ToList())).ToList();
    }

    public IReadOnlyList<MemberEntry> Search(string? email, int offset, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var query = Members.AsQueryable();
        if (!string.IsNullOrWhiteSpace(email))
        {
            var term = email.Trim().ToUpperInvariant();
            query = query.Where(m => m.Email.Contains(term));
        }
        return Entries(query.OrderBy(m => m.Email).ThenBy(m => m.Id).Skip(offset).Take(count));
    }

    public MemberEntry? Get(AccountId<MemberAccount> id) => Entries(Members.Where(m => m.Id == id.Value)).SingleOrDefault();

    public IReadOnlySet<string>? ActiveGroups(AccountId<MemberAccount> id, Guid stamp)
    {
        var now = Now;
        var row = Members.AsNoTracking().Where(m => m.Id == id.Value && m.Active && m.Stamp == stamp)
            .Select(m => new { Groups = Grants.Where(g => g.MemberId == m.Id && (g.ExpiresAt == null || g.ExpiresAt > now))
                .Select(g => g.GroupKey).ToList() })
            .SingleOrDefault();
        // Grants for groups the site no longer registers convey nothing.
        return row?.Groups.Where(g => definitions.MemberGroups.Any(d => d.Key == g)).ToHashSet(StringComparer.Ordinal);
    }

    public bool SetGrants(AccountId<StaffAccount> actor, AccountId<MemberAccount> id, IReadOnlyList<MemberGrant> grants)
    {
        if (grants.Count > definitions.MemberGroups.Count ||
            grants.Select(g => g.Group).Distinct(StringComparer.Ordinal).Count() != grants.Count ||
            grants.Any(g => !definitions.MemberGroups.Any(d => d.Key == g.Group) || g.ExpiresAt <= Now))
            return false;
        using var transaction = db.Database.BeginTransaction();
        if (!Members.Any(m => m.Id == id.Value)) return false;
        var existing = Grants.Where(g => g.MemberId == id.Value).ToList();
        var before = Describe(existing.Select(g => new MemberGrant(g.GroupKey, g.ExpiresAt)));
        var after = Describe(grants);
        if (before == after) return true;
        Grants.RemoveRange(existing);
        db.SaveChanges();
        Grants.AddRange(grants.Select(g => new GroupGrantRow { MemberId = id.Value, GroupKey = g.Group, ExpiresAt = g.ExpiresAt }));
        db.Audit(actor.Value, "Member groups changed · " + (after.Length == 0 ? "none" : after), "Member " + id.Value);
        db.SaveChanges();
        transaction.Commit();
        log?.LogInformation("Member {Member} groups changed by {Actor}", id.Value, actor.Value);
        return true;
    }

    private static string Describe(IEnumerable<MemberGrant> grants) => string.Join(", ", grants
        .OrderBy(g => g.Group, StringComparer.Ordinal)
        .Select(g => g.ExpiresAt is long expiry ? $"{g.Group} until {DateTimeOffset.FromUnixTimeSeconds(expiry):yyyy-MM-dd}" : g.Group));

    public bool SetActive(AccountId<StaffAccount> actor, AccountId<MemberAccount> id, bool active)
    {
        using var transaction = db.Database.BeginTransaction();
        var stamp = Guid.NewGuid();
        // Suspension rotates the stamp, so every session fails its next validation. Pending accounts stay pending
        // when reactivated: only verification can supply their password.
        var changed = active
            ? Members.Where(m => m.Id == id.Value && !m.Active && m.VerificationRequestedAt == null && m.PasswordHash != "")
                .ExecuteUpdate(set => set.SetProperty(m => m.Active, true).SetProperty(m => m.Stamp, stamp))
            : Members.Where(m => m.Id == id.Value && (m.Active || m.VerificationRequestedAt != null))
                .ExecuteUpdate(set => set.SetProperty(m => m.Active, false).SetProperty(m => m.Stamp, stamp)
                    .SetProperty(m => m.VerificationRequestedAt, (long?)null));
        if (changed != 1) return false;
        db.Audit(actor.Value, active ? "Member reactivated" : "Member suspended", "Member " + id.Value);
        db.SaveChanges();
        transaction.Commit();
        log?.LogInformation("Member {Member} {Change} by {Actor}", id.Value, active ? "reactivated" : "suspended", actor.Value);
        return true;
    }
}
