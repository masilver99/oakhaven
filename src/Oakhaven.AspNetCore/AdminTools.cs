using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Oakhaven.AspNetCore;

/// <summary>A module's backoffice screen. The policy must be bound to the staff scheme; the page enforces it too.</summary>
public sealed record AdminTool(string Label, string Path, string Policy);

public sealed class AdminTools(IEnumerable<AdminTool> tools, IAuthorizationService authorization)
{
    public async Task<IReadOnlyList<AdminTool>> AllowedAsync(ClaimsPrincipal user)
    {
        var allowed = new List<AdminTool>();
        foreach (var tool in tools)
            if ((await authorization.AuthorizeAsync(user, tool.Policy)).Succeeded)
                allowed.Add(tool);
        return allowed;
    }
}

public static class AdminToolRegistration
{
    public static IServiceCollection AddAdminTool(this IServiceCollection services, string label, string path, string policy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentException.ThrowIfNullOrWhiteSpace(policy);
        if (!path.StartsWith("/admin/", StringComparison.Ordinal))
            throw new ArgumentException("Admin tools live beneath /admin/ so the staff cookie reaches them.", nameof(path));
        return services.AddSingleton(new AdminTool(label, path, policy));
    }
}
