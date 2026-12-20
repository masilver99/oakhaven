using Microsoft.EntityFrameworkCore;
using Oakhaven.Core;

namespace Oakhaven.Persistence.EntityFrameworkCore;

internal sealed class AccountRow<T>
{
    public Guid Id { get; set; }
    public required string Email { get; set; }
    public required string PasswordHash { get; set; }
    public Guid Stamp { get; set; }
    public bool Active { get; set; }
    public string? Factor { get; set; }
    public Guid? FactorVersion { get; set; }
    public string? ScopeJson { get; set; }
    public StaffRole Role { get; set; }
    // Non-null only while a member is waiting for email verification.
    public long? VerificationRequestedAt { get; set; }

    internal static void Configure(ModelBuilder model, string table)
    {
        var accounts = model.Entity<AccountRow<T>>();
        accounts.ToTable(table);
        if (typeof(T) == typeof(StaffAccount))
            accounts.Property(a => a.Role).HasConversion<string>().HasMaxLength(32)
                .HasDefaultValue(StaffRole.Editor);
        else accounts.Ignore(a => a.Role).Ignore(a => a.ScopeJson).Ignore(a => a.Factor).Ignore(a => a.FactorVersion);
        if (typeof(T) != typeof(MemberAccount)) accounts.Ignore(a => a.VerificationRequestedAt);
        accounts.Property(a => a.Email).HasMaxLength(254);
        accounts.HasIndex(a => a.Email).IsUnique();
    }
}

internal sealed class AccountDirectory<T>(SiteDb db) : IAccountDirectory<T>
{
    private DbSet<AccountRow<T>> Accounts => db.Set<AccountRow<T>>();

    public LoginAccount<T>? Find(string email)
    {
        var normalized = email.Trim().ToUpperInvariant();
        var row = Accounts.AsNoTracking().SingleOrDefault(a => a.Email == normalized);
        return row == null ? null : new(new(row.Id), row.Email, row.PasswordHash, row.Stamp, row.Active);
    }

    public bool IsActive(AccountId<T> id, Guid stamp) =>
        Accounts.AsNoTracking().Any(a => a.Id == id.Value && a.Active && a.Stamp == stamp);

    public bool Create(string email, string passwordHash)
    {
        using var bootstrap = typeof(T) == typeof(StaffAccount)
            ? db.Database.BeginTransaction(System.Data.IsolationLevel.Serializable) : null;
        if (bootstrap != null && Accounts.Any(a => a.Active)) return false;
        if (Find(email) != null) return false;
        var account = new AccountRow<T>
        {
            Id = Guid.NewGuid(), Email = email.Trim().ToUpperInvariant(), PasswordHash = passwordHash,
            Stamp = Guid.NewGuid(), Active = true, Role = StaffRole.Administrator
        };
        Accounts.Add(account);
        if (bootstrap != null) db.Audit(null, "Initial administrator created", account.Id.ToString());
        try { db.SaveChanges(); bootstrap?.Commit(); }
        catch (DbUpdateException)
        {
            db.Entry(account).State = EntityState.Detached;
            bootstrap?.Rollback();
            if (Find(email) != null) return false;
            throw;
        }
        return true;
    }

    public bool Suspend(string email)
    {
        var normalized = email.Trim().ToUpperInvariant();
        var stamp = Guid.NewGuid();
        if (typeof(T) == typeof(MemberAccount))
            return Accounts.Where(a => a.Email == normalized && (a.Active || a.VerificationRequestedAt != null))
                .ExecuteUpdate(set => set.SetProperty(a => a.Active, false).SetProperty(a => a.Stamp, stamp)
                    .SetProperty(a => a.VerificationRequestedAt, (long?)null)) == 1;
        return StaffDirectory.SuspendFromConsole(db, normalized);
    }
}
