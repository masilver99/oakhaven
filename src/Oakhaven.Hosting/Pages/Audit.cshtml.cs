using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Core;

namespace Oakhaven.Hosting.Pages;

public sealed class AuditModel(IStaffSecurity security, IStaffDirectory directory) : PageModel
{
    public IReadOnlyList<AuditEntry> Events { get; private set; } = [];
    public IReadOnlyDictionary<Guid, string> Accounts { get; private set; } = null!;
    public void OnGet(long? before)
    {
        Events = security.History(before);
        Accounts = directory.Accounts().ToDictionary(a => a.Id.Value, a => a.Email);
    }
}
