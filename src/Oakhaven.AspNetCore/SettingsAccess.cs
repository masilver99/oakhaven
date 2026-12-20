using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore;

public sealed class SettingsAccess(PageDefinitions definitions, IAuthorizationService authorization,
    IAuthorizationPolicyProvider policies)
{
    public async Task<IReadOnlyList<SettingsDefinition>> AllowedAsync(ClaimsPrincipal user)
    {
        var groups = new List<SettingsDefinition>();
        foreach (var group in definitions.Settings)
            if (await policies.GetPolicyAsync(group.Permission) is { } policy &&
                (await authorization.AuthorizeAsync(user, group, policy)).Succeeded)
                groups.Add(group);
        return groups;
    }
}
