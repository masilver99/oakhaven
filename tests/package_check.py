"""Pack Oakhaven and build a separate site from the packages alone. Python 3.10+, no packages.

Each run packs a unique prerelease version into a temporary feed and restores into a temporary package cache,
so a stale copy in the global NuGet cache can never stand in for the code under test. Two consumer sites
reference only the packages (no project references), seed one page and answer HTTP on isolated ports. The bare site
leaves out Oakhaven.Hosting. The hosted site uses it for sign-in, account mail and commands.
"""
import os, re, shutil, socket, subprocess, tempfile, time
from concurrent.futures import ThreadPoolExecutor
from http.cookiejar import CookieJar
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode
from urllib.request import HTTPCookieProcessor, HTTPRedirectHandler, build_opener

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
    <!--more-->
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

HOSTED = """using Oakhaven.AspNetCore;
using Oakhaven.Core;
using Oakhaven.Hosting;
using Oakhaven.Persistence.Sqlite;

if (SiteCommand.Parse(args) is not { } command) return;
var builder = WebApplication.CreateBuilder(command.HostArguments);
builder.AddOakhavenHosting("App_Data");
builder.Services.AddOakhaven(cms => cms.Page("standard", "Content page", []));
builder.Services.Configure<AdminOptions>(admin => admin.SiteName = "Hosted check");
builder.Services.AddOakhavenSqlite(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "site.db"));

var app = builder.Build();
if (!await app.InitializeOakhavenAsync(command,
    [new("/", "standard", new(new Dictionary<string, string> { ["title"] = "Hosted check" }, []))])) return;
app.UseOakhavenHosting();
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

def run(*args, cwd):
    subprocess.run(args, cwd=cwd, check=True, creationflags=flags)

class Site:
    """One consumer site, built from the packages and running on its own port."""
    def __init__(self, work, name, program, packages=""):
        self.folder, self.name, self.log = work / name, name, work / f"{name}.log"
        self.client = build_opener(NoRedirects, HTTPCookieProcessor(CookieJar()))
        (self.folder / "Pages" / "Shared").mkdir(parents=True)
        (self.folder / f"{name}.csproj").write_text(PROJECT.replace("<!--more-->", packages))
        (self.folder / "Program.cs").write_text(program)
        (self.folder / "Pages" / "_ViewImports.cshtml").write_text(IMPORTS)
        (self.folder / "Pages" / "Shared" / "_Website.cshtml").write_text(WEBSITE)
        run("dotnet", "build", "-c", "Release", cwd=self.folder)
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            self.url = f"http://127.0.0.1:{sock.getsockname()[1]}"

    def request(self, path, data=None):
        try:
            with self.client.open(self.url + path, data and urlencode(data).encode(), timeout=10) as resp:
                return resp.status, resp.headers, resp.read().decode(errors="replace")
        except HTTPError as exc:
            return exc.code, exc.headers, ""

    def get(self, path):
        status, _, body = self.request(path)
        return status, body

    def submit(self, path, **data):
        """Post a form with the antiforgery token from the page it is on."""
        token = re.search('name="__RequestVerificationToken"[^>]*value="([^"]+)"', self.get(path)[1])[1]
        status, _, body = self.request(path, dict(data, __RequestVerificationToken=token))
        assert status == 200, (self.name, path, status)
        return body

    def command(self, *args, text=""):
        return subprocess.run(["dotnet", "run", "-c", "Release", "--no-build", "--", *args], cwd=self.folder,
                              input=text, text=True, capture_output=True, timeout=60, creationflags=flags)

    def serve(self, probe, **settings):
        with open(self.log, "w") as log:
            process = subprocess.Popen(["dotnet", "run", "-c", "Release", "--no-build", "--urls", self.url],
                                       cwd=self.folder, stdout=log, stderr=subprocess.STDOUT, creationflags=flags,
                                       env=dict(os.environ, **settings))
            try:
                for _ in range(120):
                    try:
                        if self.get("/")[0] == 200:
                            break
                    except URLError:
                        pass
                    if process.poll() is not None:
                        raise RuntimeError(f"The {self.name} site exited with {process.returncode}.")
                    time.sleep(0.5)
                probe()
            except BaseException:
                print(self.log.read_text(errors="replace")[-4000:])
                raise
            finally:
                process.terminate()
                process.wait(timeout=30)

def check_shared(site):
    for asset in ["/admin.css", "/admin.js", "/fields.js", "/blocks.js", "/oakhaven.svg"]:
        assert site.get(asset)[0] == 200, asset
    for public in ["/sitemap.xml", "/robots.txt", "/search?q=hello"]:
        assert site.get(public)[0] == 200, public
    # The packaged editor must never answer an anonymous visitor, whatever the host forgot to configure.
    for editor in ["/admin", "/admin/media", "/admin/trash", "/admin/redirects", "/admin/database",
                   "/admin/settings"]:
        status, _ = site.get(editor)
        assert status in (302, 401, 403), (site.name, editor, status)

def check_bare(work):
    site = Site(work, "bare", PROGRAM)
    def probe():
        status, body = site.get("/")
        assert status == 200 and "Served from NuGet packages." in body, (status, body[:200])
        check_shared(site)
    site.serve(probe)

def check_hosted(work):
    site = Site(work, "hosted", HOSTED, f'<PackageReference Include="Oakhaven.Hosting" Version="[{version}]" />')
    email, password = "editor@example.test", "correct horse battery"
    assert site.command("--backup").returncode == 2
    created = site.command("--create-staff", email, text=password + "\n")
    assert created.returncode == 0 and "Account created." in created.stdout, created.stdout + created.stderr
    assert (work / "hosted" / "App_Data" / "site.db").exists()
    def probe():
        _, headers, body = site.request("/")
        assert "Hosted check" in body and "default-src 'self'" in headers["Content-Security-Policy"]
        check_shared(site)
        for closed in ["/members", "/admin/staff", "/admin/members", "/admin/audit"]:
            status, headers, _ = site.request(closed)
            assert status == 302 and "/login?" in headers["Location"], (closed, status)
        for form in ["/members/login", "/members/register", "/members/recovery", "/admin/recovery"]:
            assert site.get(form)[0] == 200, form
        # A password alone never signs staff in.
        assert "Set up your authenticator" in site.submit("/admin/login", email=email, password=password)
        assert site.get("/admin")[0] == 302
        site.submit("/admin/recovery", email=email)
        letter, = (work / "hosted" / "App_Data" / "mail").glob("*.txt")
        assert "https://www.example.test/admin/recovery?code=" in letter.read_text()
    site.serve(probe, Oakhaven__PublicUrl="https://www.example.test")

with tempfile.TemporaryDirectory(prefix="oakhaven-packages-") as temp:
    work = Path(temp)
    run("dotnet", "pack", str(project / "Oakhaven.slnx"), "-c", "Release", "-warnaserror",
        f"-p:Version={version}", "-o", str(work / "feed"), cwd=project)
    (work / "NuGet.config").write_text(NUGET)
    with ThreadPoolExecutor() as pool:
        for check in [pool.submit(check_bare, work), pool.submit(check_hosted, work)]:
            check.result()
    shutil.rmtree(work / "packages-cache", ignore_errors=True)

print(f"Oakhaven package checks passed ({version})")
