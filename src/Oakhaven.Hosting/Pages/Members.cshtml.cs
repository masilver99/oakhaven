using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Core;

namespace Oakhaven.Hosting.Pages;

public sealed class MembersModel(IMemberDirectory directory, PageDefinitions definitions, TimeProvider clock) : PageModel
{
    private const int PageSize = 25;
    private AccountId<StaffAccount> Actor => new(Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!));

    public IReadOnlyList<MemberGroupDefinition> Groups => definitions.MemberGroups;
    public IReadOnlyList<MemberEntry> Members { get; private set; } = [];
    public bool HasMore { get; private set; }
    public string? Query { get; private set; }
    public int Number { get; private set; } = 1;
    public string? Error { get; private set; }
    public long Now => clock.GetUtcNow().ToUnixTimeSeconds();

    public void OnGet(string? q, int p = 1) => Load(q, p);

    private void Load(string? q, int p)
    {
        Query = q?.Trim() is { Length: > 0 and <= 254 } term ? term : null;
        Number = p is > 0 and < 10000 ? p : 1;
        var rows = directory.Search(Query, (Number - 1) * PageSize, PageSize + 1);
        HasMore = rows.Count > PageSize;
        Members = rows.Take(PageSize).ToList();
    }

    public IActionResult OnPostGroups(Guid id, string? q, int p = 1)
    {
        var grants = new List<MemberGrant>();
        foreach (var key in Request.Form["group"])
        {
            if (key == null || !Groups.Any(g => g.Key == key)) return BadRequest();
            long? expires = null;
            var date = Request.Form["expires." + key].ToString();
            if (date.Length > 0)
            {
                if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                    return BadRequest();
                // A grant lasts through the chosen day, in UTC.
                expires = new DateTimeOffset(day.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds();
                if (expires <= Now) return Invalid("Choose an expiry date in the future.", q, p);
            }
            grants.Add(new(key, expires));
        }
        if (directory.Get(new(id)) == null) return NotFound();
        return directory.SetGrants(Actor, new(id), grants)
            ? RedirectToPage(new { q, p, notice = "Groups saved." })
            : Invalid("No changes saved. Check the selected groups.", q, p);
    }

    public IActionResult OnPostStatus(Guid id, bool active, string? q, int p = 1)
    {
        if (directory.Get(new(id)) is not { } member) return NotFound();
        if (directory.SetActive(Actor, new(id), active))
            return RedirectToPage(new { q, p, notice = active ? "Member reactivated." : "Member suspended." });
        return Invalid(active && member.Status == MemberStatus.Suspended
            ? "This account never completed email verification, so it has no password and cannot be reactivated."
            : "No changes saved.", q, p);
    }

    private PageResult Invalid(string error, string? q, int p)
    {
        Error = error;
        Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        Load(q, p);
        return Page();
    }
}
