"""Pack Oakhaven and build a separate site from the packages alone. Python 3.10+, no packages.

Each run packs a unique prerelease version into a temporary feed and restores into a temporary package cache,
so a stale copy in the global NuGet cache can never stand in for the code under test. The consumer site
references only the packages (no project references), seeds one page and answers HTTP on an isolated port.
"""
import shutil, socket, subprocess, sys, tempfile, time
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.request import HTTPRedirectHandler, build_opener

project = Path(__file__).resolve().parents[1]
flags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
version = f"0.0.0-check.{int(time.time())}"

PROJECT = f"""<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Oakhaven.AspNetCore" Version="[{version}]" />
    <PackageReference Include="Oakhaven.Persistence.Sqlite" Version="[{version}]" />
    <PackageReference Include="Oakhaven.StarterKit" Version="[{version}]" />
  </ItemGroup>
</Project>
"""

NUGET = """<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <config><add key="globalPackagesFolder" value="packages-cache" /></config>
  <packageSources>
    <clear />
    <add key="oakhaven-local" value="feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="oakhaven-local"><package pattern="Oakhaven.*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"""

PROGRAM = """using Oakhaven.AspNetCore;
using Oakhaven.Core;
using Oakhaven.Persistence.Sqlite;
using Oakhaven.StarterKit;

var builder = WebApplication.CreateBuilder(args);
var data = Path.Combine(builder.Environment.ContentRootPath, "App_Data");
Directory.CreateDirectory(data);
builder.Services.AddOakhaven(cms =>
{
    cms.Page("standard", "Content page", []);
    cms.AddSharedNotice();
    cms.AddQuotation();
    cms.AllowBlocks("standard", "quote");
});
// A real host signs staff and members in through these schemes. The check only needs them to exist.
builder.Services.AddAuthentication().AddCookie(StaffPermissions.Scheme).AddCookie(MemberAccess.Scheme);
builder.Services.AddSingleton<IMediaFiles>(new FolderMediaFiles(Path.Combine(data, "media")));
builder.Services.AddSingleton(sp => new MediaRenditions(sp.GetRequiredService<IMediaFiles>(),
    Path.Combine(data, "renditions"), sp.GetRequiredService<ILogger<MediaRenditions>>()));
builder.Services.AddOakhavenSqlite(Path.Combine(data, "site.db"));
builder.WebHost.UseStaticWebAssets();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.ValidateOakhaven();
    scope.ServiceProvider.GetRequiredService<ISiteInitializer>().Initialize([
        new SeedPage("/", "standard", new(new Dictionary<string, string> { ["title"] = "Package check" },
            [new(Guid.NewGuid(), "quote", 1, new Dictionary<string, string>
                { ["quote"] = "Served from NuGet packages.", ["credit"] = "Package check" })]))
    ]);
}
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapOakhavenModules();
app.MapRazorPages();
app.Run();
"""

IMPORTS = """@using Oakhaven.Delivery
@using Oakhaven.AspNetCore
@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers
"""

WEBSITE = """@model SiteView
<!doctype html><html><head><title>@Model.Content.Title</title></head><body>
<h1>@Model.Content.Title</h1>
@await Html.CmsBodyAsync(Model)
</body></html>
"""

class NoRedirects(HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None

client = build_opener(NoRedirects)

def get(path):
    try:
        with client.open(url + path, timeout=5) as resp:
            return resp.status, resp.read().decode(errors="replace")
    except HTTPError as exc:
        return exc.code, ""

def run(*args, cwd):
    subprocess.run(args, cwd=cwd, check=True, creationflags=flags)

with tempfile.TemporaryDirectory(prefix="oakhaven-packages-") as temp:
    work = Path(temp)
    run("dotnet", "pack", str(project / "Oakhaven.slnx"), "-c", "Release", "-warnaserror",
        f"-p:Version={version}", "-o", str(work / "site" / "feed"), cwd=project)
    site = work / "site"
    (site / "Pages" / "Shared").mkdir(parents=True)
    (site / "PackageCheck.csproj").write_text(PROJECT)
    (site / "NuGet.config").write_text(NUGET)
    (site / "Program.cs").write_text(PROGRAM)
    (site / "Pages" / "_ViewImports.cshtml").write_text(IMPORTS)
    (site / "Pages" / "Shared" / "_Website.cshtml").write_text(WEBSITE)
    run("dotnet", "build", "-c", "Release", cwd=site)

    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    url = f"http://127.0.0.1:{port}"
    log = open(work / "site.log", "w")
    process = subprocess.Popen(["dotnet", "run", "-c", "Release", "--no-build", "--urls", url],
                               cwd=site, stdout=log, stderr=subprocess.STDOUT, creationflags=flags)
    try:
        for _ in range(120):
            try:
                if get("/")[0] == 200:
                    break
            except URLError:
                pass
            if process.poll() is not None:
                raise SystemExit(f"Consumer site exited with {process.returncode}. See its log above.")
            time.sleep(0.5)
        status, body = get("/")
        assert status == 200 and "Served from NuGet packages." in body, (status, body[:200])
        for asset in ["/admin.css", "/admin.js", "/fields.js", "/blocks.js", "/oakhaven.svg"]:
            assert get(asset)[0] == 200, asset
        for public in ["/sitemap.xml", "/robots.txt", "/search?q=hello"]:
            assert get(public)[0] == 200, public
        # The packaged editor must never answer an anonymous visitor, whatever the host forgot to configure.
        for editor in ["/admin", "/admin/media", "/admin/trash", "/admin/redirects", "/admin/database",
                       "/admin/settings"]:
            status, _ = get(editor)
            assert status in (302, 401, 403), (editor, status)
    finally:
        process.terminate()
        process.wait(timeout=30)
        log.close()
        if sys.exc_info()[0] is not None:
            print((work / "site.log").read_text(errors="replace")[-4000:])
    shutil.rmtree(site / "packages-cache", ignore_errors=True)

print(f"Oakhaven package checks passed ({version})")
