using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Oakhaven.Pages;

public class SiteModel(ContentService content) : PageModel
{
    public SiteView Site {get;private set;} = null!;
    public IActionResult OnGet(string? slug)
    {
        var site=content.Public("/"+(slug??"").Trim('/').ToLowerInvariant());
        if(site==null)return NotFound();
        Site=site;
        return Page();
    }
}
