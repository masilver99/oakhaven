using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Oakhaven.Delivery;

namespace Oakhaven.AspNetCore.Pages;

public sealed class SiteModel(IPublishedPages pages) : PageModel
{
    public SiteView Site { get; private set; } = null!;

    public IActionResult OnGet(string? slug)
    {
        if (pages.Get(slug ?? "/") is not { } site)
            return NotFound();

        if (site.RedirectPath is string redirect) return LocalRedirectPermanent(redirect);
        Site = site;
        return Page();
    }
}
