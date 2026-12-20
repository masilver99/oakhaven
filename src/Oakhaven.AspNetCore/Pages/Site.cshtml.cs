using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Delivery;

namespace Oakhaven.AspNetCore.Pages;

public sealed class SiteModel(IPublishedPages pages) : PageModel
{
    public SiteView Site { get; private set; } = null!;
    public bool Denied { get; private set; }

    public async Task<IActionResult> OnGetAsync(string? slug)
    {
        var path = slug ?? "/";
        var site = pages.Get(path);
        // A moved page answers at its old address with a permanent redirect, after the same audience check.
        var moved = site is null ? pages.Redirect(path) : null;
        var target = moved is null ? site : pages.Get(moved);
        // Decide access before a 404 or redirect, so neither reveals what a restricted branch contains.
        switch (await HttpContext.DecideAsync(target?.Access ?? pages.AccessFor(path)))
        {
            case AccessOutcome.SignIn:
                return Challenge(MemberAccess.Scheme);
            case AccessOutcome.Denied:
                Denied = true;
                Response.StatusCode = StatusCodes.Status403Forbidden;
                return Page();
        }
        if (moved != null)
            return LocalRedirectPermanent(moved + Request.QueryString);
        if (site is null)
            return NotFound();

        if (site.RedirectPath is string redirect) return LocalRedirectPermanent(redirect);
        var member = await HttpContext.GetMemberAsync();
        Site = site with { Links = site.Links.Where(link => link.Access.Allows(member?.Groups)).ToList() };
        return Page();
    }
}
