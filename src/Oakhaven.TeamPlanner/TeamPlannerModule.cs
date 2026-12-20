using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.AspNetCore;
using Oakhaven.Core;
using Oakhaven.Delivery;
using Oakhaven.Persistence.EntityFrameworkCore;

namespace Oakhaven.TeamPlanner;

public sealed record PlannerOptions(bool Enabled);

/// <summary>Reads only the name of published roster records. Drafts and other fields stay out of the planner.</summary>
public sealed class PlannerRoster(IPublishedRecords records, PlannerModuleOptions options)
{
    public string? Name(Guid player) => records.ById(options.Roster, player)?.Name;
    public IReadOnlyList<(Guid Id, string Name)> All() =>
        records.List(options.Roster, 0, 500).Select(r => (r.Id, r.Name)).ToList();
}

public sealed record PlannerModuleOptions(string Roster);

/// <summary>Admits a member to a practice or team only when they coach that team.</summary>
public sealed class CoachesTeam : IAuthorizationRequirement;

internal sealed class CoachesTeamHandler(PlannerStore store) : AuthorizationHandler<CoachesTeam, Practice>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, CoachesTeam requirement, Practice practice)
    {
        if (TeamPlannerModule.MemberId(context.User) is Guid member && store.Coaches(member, practice.TeamId))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Team Planner: a mounted member app at /members/planner. Coaches schedule practices for the teams they are
/// assigned and record attendance for squad players from the published roster. It needs no CMS rights.
/// </summary>
public sealed class TeamPlannerModule(string rosterCollection = "players") : IOakhavenModule
{
    public const string ModuleKey = "club.planner";
    public const string CoachGroup = "coaches";
    public const string CoachPolicy = "club.planner.coach";
    public const string PracticePolicy = "club.planner.view-practice";
    public const string StaffPolicy = "club.planner.staff";
    public const string Mount = "/members/planner";

    public string Key => ModuleKey;
    public Version Version => new(1, 0);
    public IEnumerable<Type> RequiredServices => [typeof(ModuleDatabase), typeof(PlannerStore), typeof(PlannerRoster)];

    public void Register(PageDefinitionsBuilder cms, IServiceCollection services)
    {
        cms.MemberGroup(CoachGroup, "Coaches");
        cms.ReserveRoute(Mount);
        cms.Settings<PlannerOptions>(ModuleKey, "Team Planner", StaffPermissions.Settings,
            [new("enabled", "Team Planner enabled", "App", "boolean", Required: true,
                Hint: "When disabled, the planner, its links and its API are unavailable. Attendance data is kept.")],
            new Dictionary<string, string> { ["enabled"] = "true" },
            values => new(values["enabled"] != "false"));

        services.AddSingleton(new PlannerModuleOptions(rosterCollection));
        services.AddScoped(sp => PlannerDb.Create(sp.GetRequiredService<ModuleDatabase>()));
        services.AddScoped<IModuleSchema, PlannerSchema>();
        services.AddScoped<PlannerStore>();
        services.AddScoped<PlannerRoster>();
        services.AddScoped<IAuthorizationHandler, CoachesTeamHandler>();
        services.AddAuthorization(options =>
        {
            options.AddMemberGroupPolicy(CoachPolicy, CoachGroup);
            options.AddPolicy(PracticePolicy, policy => policy.AddAuthenticationSchemes(MemberAccess.Scheme)
                .RequireAuthenticatedUser().RequireClaim("directory", MemberAccess.Scheme)
                .RequireClaim(MemberAccess.GroupClaim, CoachGroup).AddRequirements(new CoachesTeam()));
            options.AddPolicy(StaffPolicy, policy => policy.AddAuthenticationSchemes(StaffPermissions.Scheme)
                .RequireAuthenticatedUser().RequireClaim("directory", StaffPermissions.Scheme)
                .RequireClaim(StaffPermissions.Claim, StaffPermissions.Members));
        });
        services.AddAdminTool("Team Planner", "/admin/planner", StaffPolicy);
        services.AddMemberApp("Team Planner", Mount, CoachPolicy, IsEnabled);
    }

    public static bool IsEnabled(IServiceProvider services) =>
        services.GetRequiredService<ISiteSettings>().Get<PlannerOptions>(ModuleKey).Enabled;

    internal static Guid? MemberId(ClaimsPrincipal user) =>
        user.FindFirstValue("directory") == MemberAccess.Scheme &&
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public void MapEndpoints(IEndpointRouteBuilder routes)
    {
        // The API fails closed: disabled returns 404, a missing session 401, another team's practice 404.
        var api = routes.MapGroup(Mount + "/api").RequireAuthorization(CoachPolicy)
            .AddEndpointFilter(async (context, next) =>
                IsEnabled(context.HttpContext.RequestServices) ? await next(context) : Results.NotFound());

        api.MapGet("/practices/{id:guid}", async Task<IResult> (Guid id, HttpContext http, PlannerStore practices,
            PlannerRoster roster, IAuthorizationService authorization) =>
        {
            var practice = practices.Find(id);
            if (practice is null) return Results.NotFound();
            if (!(await authorization.AuthorizeAsync(http.User, practice, PracticePolicy)).Succeeded)
                return Results.NotFound();
            var team = practices.Team(practice.TeamId)!;
            var attendance = practices.AttendanceFor(id);
            return Results.Ok(new
            {
                practice.Id, Team = team.Name, Date = practice.Date.ToString("yyyy-MM-dd"),
                Time = practice.Time?.ToString("HH:mm"), practice.Focus,
                Players = team.Squad.Select(p => (Id: p, Name: roster.Name(p))).Where(p => p.Name != null)
                    .OrderBy(p => p.Name).Select(p => new
                    {
                        p.Id, p.Name,
                        State = attendance.TryGetValue(p.Id, out var state) ? state.ToString().ToLowerInvariant() : null
                    })
            });
        });
    }
}
