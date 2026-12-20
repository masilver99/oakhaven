using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Oakhaven.AspNetCore;

/// <summary>A mounted member application. The hub lists it only when it is enabled and the policy admits the member.</summary>
public sealed record MemberApp(string Label, string Path, string Policy, Func<IServiceProvider, bool> IsEnabled);

public sealed class MemberApps(IEnumerable<MemberApp> apps, IAuthorizationService authorization, IServiceProvider services)
{
    /// <summary>Hiding a shortcut is a convenience. Every app route enforces the same checks itself.</summary>
    public async Task<IReadOnlyList<MemberApp>> AllowedAsync(ClaimsPrincipal member)
    {
        var allowed = new List<MemberApp>();
        foreach (var app in apps)
            if (app.IsEnabled(services) && (await authorization.AuthorizeAsync(member, app.Policy)).Succeeded)
                allowed.Add(app);
        return allowed;
    }
}

public static class MemberAppRegistration
{
    public static IServiceCollection AddMemberApp(this IServiceCollection services, string label, string path, string policy,
        Func<IServiceProvider, bool> isEnabled)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentException.ThrowIfNullOrWhiteSpace(policy);
        ArgumentNullException.ThrowIfNull(isEnabled);
        if (!path.StartsWith('/')) throw new ArgumentException("Use a site-relative app path.", nameof(path));
        return services.AddSingleton(new MemberApp(label, path, policy, isEnabled));
    }
}
