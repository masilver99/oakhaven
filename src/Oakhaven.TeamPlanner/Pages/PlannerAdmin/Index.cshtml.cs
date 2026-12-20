using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Core;

namespace Oakhaven.TeamPlanner.Pages.PlannerAdmin;

/// <summary>Staff backoffice tool: teams, coach assignments, squads and an aggregate attendance report.</summary>
[Authorize(Policy = TeamPlannerModule.StaffPolicy)]
public sealed class IndexModel(PlannerStore store, PlannerRoster roster, IMemberDirectory members, IStaffSecurity audit) : PageModel
{
    public IReadOnlyList<PlannerTeam> Teams { get; private set; } = [];
    public IReadOnlyList<(Guid Id, string Name)> Players { get; private set; } = [];
    public IReadOnlyList<MemberEntry> Coaches { get; private set; } = [];
    public IReadOnlyList<PracticeSummary> Report { get; private set; } = [];
    public string? Error { get; private set; }
    private Guid Actor => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public void OnGet() => Load();

    private void Load()
    {
        Teams = store.Teams();
        Players = roster.All();
        // Only active members holding the Coaches group can be assigned. Expired grants are excluded.
        Coaches = members.Search(null, 0, 500).Where(m => m.Status == MemberStatus.Active &&
            m.Grants.Any(g => g.Group == TeamPlannerModule.CoachGroup &&
                (g.ExpiresAt == null || g.ExpiresAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds()))).ToList();
        Report = store.Report();
    }

    public IActionResult OnPostCreate(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 80) return Invalid("Enter a team name of up to 80 characters.");
        if (store.CreateTeam(name) is not Guid id) return Invalid("A team with that name already exists.");
        audit.Record(Actor, "Planner team created", "Team " + id);
        return RedirectToPage(new { notice = "Team created." });
    }

    public IActionResult OnPostAssign(Guid team)
    {
        Load();
        if (!Teams.Any(t => t.Id == team)) return NotFound();
        var coaches = new List<Guid>();
        foreach (var value in Request.Form["coach"])
            if (Guid.TryParse(value, out var id) && Coaches.Any(c => c.Id.Value == id)) coaches.Add(id);
            else return BadRequest();
        var squad = new List<Guid>();
        foreach (var value in Request.Form["player"])
            if (Guid.TryParse(value, out var id) && Players.Any(p => p.Id == id)) squad.Add(id);
            else return BadRequest();
        if (!store.Assign(team, coaches, squad)) return Invalid("No changes saved.");
        audit.Record(Actor, $"Planner team assigned · {coaches.Count} coaches · {squad.Count} players", "Team " + team);
        return RedirectToPage(new { notice = "Team saved." });
    }

    private PageResult Invalid(string error)
    {
        Error = error;
        Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        Load();
        return Page();
    }
}
