using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Oakhaven.TeamPlanner.Pages;

/// <summary>Every planner page answers 404 while the app is disabled, after the mount policy has run.</summary>
public abstract class PlannerPage : PageModel
{
    protected Guid Member => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public override async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        if (!TeamPlannerModule.IsEnabled(HttpContext.RequestServices))
        {
            context.Result = NotFound();
            return;
        }
        await next();
    }
}
