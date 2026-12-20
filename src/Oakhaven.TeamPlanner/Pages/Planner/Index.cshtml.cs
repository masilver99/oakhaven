using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Oakhaven.TeamPlanner.Pages.Planner;

[Authorize(Policy = TeamPlannerModule.CoachPolicy)]
public sealed class IndexModel(PlannerStore store, TimeProvider clock) : PlannerPage
{
    public IReadOnlyList<(PlannerTeam Team, IReadOnlyList<Practice> Practices)> Teams { get; private set; } = [];
    public string? Error { get; private set; }
    public DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public void OnGet() => Load();

    private void Load() => Teams = store.CoachedBy(Member)
        .Select(t => (t, (IReadOnlyList<Practice>)store.Practices(t.Id))).ToList();

    public IActionResult OnPostSchedule(Guid team, string? date, string? time, string? focus)
    {
        if (!store.Coaches(Member, team)) return NotFound();
        TimeOnly? start = null;
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return Invalid("Enter a valid date.");
        if (!string.IsNullOrEmpty(time))
        {
            if (!TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                return Invalid("Enter a valid start time.");
            start = parsed;
        }
        if (day < Today.AddDays(-1) || day > Today.AddYears(2)) return Invalid("Choose a date between today and two years ahead.");
        if (string.IsNullOrWhiteSpace(focus) || focus.Trim().Length > PlannerStore.MaxFocus)
            return Invalid($"Enter a practice focus of up to {PlannerStore.MaxFocus} characters.");
        return store.Schedule(Member, team, day, start, focus) is Guid id
            ? RedirectToPage("/Planner/Practice", new { id })
            : Invalid("The practice could not be scheduled.");
    }

    private PageResult Invalid(string error)
    {
        Error = error;
        Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        Load();
        return Page();
    }
}
