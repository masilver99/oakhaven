namespace Oakhaven.Core;

// Separate closed generic types prevent resolving a member ID through the staff directory.
public sealed class StaffAccount;
public sealed class MemberAccount;
public readonly record struct AccountId<T>(Guid Value);
public sealed record LoginAccount<T>(AccountId<T> Id, string Email, string PasswordHash, Guid Stamp, bool Active)
{
    public override string ToString() => $"{typeof(T).Name} {Id.Value}";
}

public interface IAccountDirectory<T>
{
    LoginAccount<T>? Find(string email);
    bool IsActive(AccountId<T> id, Guid stamp);
    bool Create(string email, string passwordHash);
    bool Suspend(string email);
}
