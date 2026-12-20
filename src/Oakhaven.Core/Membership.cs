using System.Text.Json.Serialization;

namespace Oakhaven.Core;

/// <summary>An approved website member group. Only staff with member management can grant it.</summary>
public sealed record MemberGroupDefinition(string Key, string Label);

/// <summary>
/// A page's own audience rule. No groups means any active member. Otherwise the member needs any listed group.
/// Rules are stored in each revision, so an access change takes effect when that revision is published.
/// </summary>
public sealed record PageAccess(string[] Groups)
{
    [JsonIgnore]
    public bool IsValid => Groups != null && Groups.Length <= 20 && Groups.Distinct(StringComparer.Ordinal).Count() == Groups.Length;
}

/// <summary>The combined rules of a page and all its published ancestors. Every rule must pass.</summary>
public sealed record AccessRequirement(IReadOnlyList<PageAccess> Rules)
{
    public static AccessRequirement Public { get; } = new([]);
    public bool IsPublic => Rules.Count == 0;
    public bool MembersOnly => Rules.Count > 0 && Rules.All(r => r.Groups.Length == 0);

    public AccessRequirement And(PageAccess? rule) => rule == null ? this : new([.. Rules, rule]);

    /// <param name="groups">The visitor's current groups, or null for a visitor with no active member session.</param>
    public bool Allows(IReadOnlySet<string>? groups) =>
        Rules.Count == 0 || groups != null && Rules.All(r => r.Groups.Length == 0 || r.Groups.Any(groups.Contains));

    public string Describe(IReadOnlyList<MemberGroupDefinition> definitions)
    {
        if (IsPublic) return "Everyone";
        var groups = Rules.Where(r => r.Groups.Length > 0).Select(r => string.Join(" or ",
            r.Groups.Select(g => definitions.FirstOrDefault(d => d.Key == g)?.Label ?? g))).ToList();
        return groups.Count == 0 ? "Signed-in members" : "Members in " + string.Join(", and ", groups);
    }
}

public sealed record MemberGrant(string Group, long? ExpiresAt);
public sealed record MemberEntry(AccountId<MemberAccount> Id, string Email, MemberStatus Status, IReadOnlyList<MemberGrant> Grants);
public enum MemberStatus { Pending, Active, Suspended }

/// <summary>Staff-facing member administration. Callers enforce the staff permission.</summary>
public interface IMemberDirectory
{
    IReadOnlyList<MemberEntry> Search(string? email, int offset, int count);
    MemberEntry? Get(AccountId<MemberAccount> id);

    /// <summary>Current unexpired groups of an active session, or null when the session is no longer valid.</summary>
    IReadOnlySet<string>? ActiveGroups(AccountId<MemberAccount> id, Guid stamp);

    /// <summary>Replaces the member's grants. Group changes keep the member signed in.</summary>
    bool SetGrants(AccountId<StaffAccount> actor, AccountId<MemberAccount> id, IReadOnlyList<MemberGrant> grants);

    /// <summary>Suspension ends sessions. Reactivation applies only to a verified account.</summary>
    bool SetActive(AccountId<StaffAccount> actor, AccountId<MemberAccount> id, bool active);
}

public sealed partial class PageDefinitionsBuilder
{
    private readonly List<MemberGroupDefinition> groups = [];
    private readonly List<string> reserved = ["/admin", "/members", "/search", "/media"];

    public void MemberGroup(string key, string label)
    {
        ValidateKey(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (key.Length > 64) throw new ArgumentException($"Member group key '{key}' is too long.");
        var existing = groups.FirstOrDefault(g => g.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (existing != null && existing != new MemberGroupDefinition(key, label))
            throw new ArgumentException($"Member group '{key}' is already registered with another label.");
        if (existing == null) groups.Add(new(key, label));
    }

    /// <summary>Reserves a route prefix ahead of the CMS catch-all, for an app mount or host endpoint.</summary>
    public void ReserveRoute(string prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix) || !prefix.StartsWith('/') || prefix.Length < 2 || prefix.EndsWith('/') ||
            !System.Text.RegularExpressions.Regex.IsMatch(prefix, @"\A(/[a-z0-9]+(-[a-z0-9]+)*)+\z"))
            throw new ArgumentException($"Invalid reserved route '{prefix}'.");
        if (!reserved.Contains(prefix)) reserved.Add(prefix);
    }
}
