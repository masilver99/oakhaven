namespace Oakhaven.Core;

public sealed record StaffFactor(string? ProtectedData, Guid? Version);
public sealed record AuditEntry(long Id, long Time, Guid? Actor, string Action, string Target);

// One instance per request, populated only after staff cookie validation.
public sealed class StaffActor
{
    public Guid? Id { get; set; }
}

public interface IStaffSecurity
{
    StaffFactor? Read(Guid id, Guid stamp);
    Guid? Verify(Guid id, Guid stamp, Guid? version, string protectedData, bool enrolling, bool backup);
    bool ResetPassword(Guid id, Guid stamp, string passwordHash);
    void Record(Guid? actor, string action, string target);
    IReadOnlyList<AuditEntry> History(long? before);
}
