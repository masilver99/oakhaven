namespace Oakhaven.Core;

public enum StaffRole { Editor = 1, Publisher, Administrator }

// Null scope denotes the whole site. Selected branches and collections are independent.
public sealed record StaffScope(int[] Branches, string[] Collections)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => Branches != null && Collections != null &&
        (Branches.Length > 0 || Collections.Length > 0) &&
        Branches.All(id => id > 0) && Collections.All(key => !string.IsNullOrWhiteSpace(key));
}

public sealed record StaffEntry(AccountId<StaffAccount> Id, string Email, StaffRole Role, bool Active, StaffScope? Scope);
public sealed record StaffInvite(Guid Id, string Email, StaffRole Role, long ExpiresAt, StaffScope? Scope);

public interface IStaffDirectory
{
    IReadOnlyList<StaffEntry> Accounts();
    IReadOnlyList<StaffInvite> Invitations();
    StaffEntry? Current(AccountId<StaffAccount> id, Guid stamp);
    StaffInvite? Invite(AccountId<StaffAccount> administrator, string email, StaffRole role, StaffScope? scope = null);
    bool Revoke(AccountId<StaffAccount> administrator, Guid invitation);
    StaffInvite? Pending(Guid invitation);
    bool Accept(Guid invitation, string passwordHash);
    bool Change(AccountId<StaffAccount> administrator, AccountId<StaffAccount> target, StaffRole role, bool active, StaffScope? scope);
}
