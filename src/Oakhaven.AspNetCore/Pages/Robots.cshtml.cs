using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Oakhaven.AspNetCore.Pages;

public sealed class RobotsModel : PageModel
{
    public IActionResult OnGet() => Content(
        "User-agent: *\nDisallow: /admin\nDisallow: /members\nDisallow: /search\n" +
        $"Sitemap: {Request.Scheme}://{Request.Host}/sitemap.xml\n", "text/plain; charset=utf-8");
}
