namespace Oakhaven.Core;

public readonly record struct PendingMember(AccountId<MemberAccount> Id, Guid Stamp);

public interface IMemberEnrollment
{
    public static TimeSpan Lifetime => TimeSpan.FromHours(1);
    public static TimeSpan ResendDelay => TimeSpan.FromMinutes(1);

    PendingMember? Request(string email);
    bool IsPending(PendingMember member);
    bool Activate(PendingMember member, string passwordHash);

    /// <summary>
    /// Replaces the password of an active member whose security stamp still matches. Rotating the stamp consumes the
    /// reset link and signs out every session.
    /// </summary>
    bool ResetPassword(AccountId<MemberAccount> id, Guid stamp, string passwordHash);
}
