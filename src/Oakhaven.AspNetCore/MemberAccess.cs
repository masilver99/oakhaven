using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore;

/// <summary>A validated website member session. It never conveys CMS staff authority.</summary>
public sealed record MemberSession(AccountId<MemberAccount> Id, string Email, IReadOnlySet<string> Groups)
{
    public bool InGroup(string key) => Groups.Contains(key);
}

/// <summary>Resolves the website member for the current request through the member scheme only.</summary>
public interface ICurrentMember
{
    Task<MemberSession?> GetAsync();
}

public enum AccessOutcome { Allowed, SignIn, Denied }

public static class MemberAccess
{
    public const string Scheme = "Member";
    public const string GroupClaim = "oakhaven.group";
    public const string LoginPath = "/members/login";
    private static readonly object CacheKey = new();

    /// <summary>
    /// Authenticates the member cookie once per request. The cookie handler revalidates the account and reloads
    /// current group grants, so a revoked grant fails the next request without signing the member out.
    /// </summary>
    public static async Task<MemberSession?> GetMemberAsync(this HttpContext http)
    {
        if (http.Items.TryGetValue(CacheKey, out var cached)) return (MemberSession?)cached;
        var result = await http.AuthenticateAsync(Scheme);
        MemberSession? session = null;
        if (result.Succeeded && result.Principal is { } user && user.FindFirstValue("directory") == Scheme &&
            Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            session = new(new(id), user.FindFirstValue(ClaimTypes.Name) ?? "",
                user.FindAll(GroupClaim).Select(c => c.Value).ToHashSet(StringComparer.Ordinal));
        http.Items[CacheKey] = session;
        return session;
    }

    public static async Task<AccessOutcome> DecideAsync(this HttpContext http, AccessRequirement access)
    {
        if (access.IsPublic) return AccessOutcome.Allowed;
        var member = await http.GetMemberAsync();
        return access.Allows(member?.Groups) ? AccessOutcome.Allowed
            : member == null ? AccessOutcome.SignIn : AccessOutcome.Denied;
    }

    /// <summary>A policy bound to the member scheme that admits members holding any of the groups.</summary>
    public static AuthorizationOptions AddMemberGroupPolicy(this AuthorizationOptions options, string name, params string[] groups)
    {
        if (groups.Length == 0) throw new ArgumentException("Name at least one member group.", nameof(groups));
        options.AddPolicy(name, policy => policy.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser()
            .RequireClaim("directory", Scheme).RequireClaim(GroupClaim, groups));
        return options;
    }
}

internal sealed class CurrentMember(IHttpContextAccessor accessor) : ICurrentMember
{
    public Task<MemberSession?> GetAsync() =>
        accessor.HttpContext is { } http ? http.GetMemberAsync() : Task.FromResult<MemberSession?>(null);
}
