using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Oakhaven.TeamPlanner.Pages.Planner;

[Authorize(Policy = TeamPlannerModule.CoachPolicy)]
public sealed class PracticeModel(PlannerStore store, PlannerRoster roster, IAuthorizationService authorization) : PlannerPage
{
    public Practice Practice { get; private set; } = null!;
    public PlannerTeam Team { get; private set; } = null!;
    public IReadOnlyList<(Guid Id, string Name)> Players { get; private set; } = [];
    public IReadOnlyDictionary<Guid, Attendance> Marks { get; private set; } = new Dictionary<Guid, Attendance>();
    public int Unavailable { get; private set; }

    // A coach group grant alone is not enough: the member must coach this practice's team. Hide other teams' practices.
    private async Task<bool> LoadAsync(Guid id)
    {
        if (store.Find(id) is not { } practice ||
            !(await authorization.AuthorizeAsync(User, practice, TeamPlannerModule.PracticePolicy)).Succeeded)
            return false;
        Practice = practice;
        Team = store.Team(practice.TeamId)!;
        var named = Team.Squad.Select(p => (Id: p, Name: roster.Name(p))).ToList();
        Players = named.Where(p => p.Name != null).Select(p => (p.Id, p.Name!)).OrderBy(p => p.Item2).ToList();
        Unavailable = named.Count - Players.Count;
        Marks = store.AttendanceFor(id);
        return true;
    }

    public async Task<IActionResult> OnGetAsync(Guid id) => await LoadAsync(id) ? Page() : NotFound();

    public async Task<IActionResult> OnPostMarkAsync(Guid id, Guid player, string? state)
    {
        if (!await LoadAsync(id)) return NotFound();
        if (state is not ("in" or "out" or "clear")) return BadRequest();
        Attendance? value = state == "in" ? Attendance.In : state == "out" ? Attendance.Out : null;
        // Only squad players still on the published roster can be marked.
        if (!Players.Any(p => p.Id == player) || !store.Mark(Member, id, player, value)) return BadRequest();
        return Redirect($"/members/planner/practices/{id}#player-{player}");
    }
}
