# Oakhaven

A local ASP.NET Core 10 Razor Pages proof of concept for editing and publishing a website. Run on a personal development machine. Anyone who can reach the server has editor access. Do not expose it through a proxy or tunnel.

## Start

Install the .NET 10 SDK or a compatible later SDK with the .NET 10 ASP.NET Core runtime. First restore requires NuGet access or cached packages. On Windows double-click **Start-Oakhaven.cmd**. From this directory you can also run

```powershell
dotnet run --project Oakhaven.csproj
```

Open [the editor](http://127.0.0.1:5188/admin) and [the visitor site](http://127.0.0.1:5188/fixtures) in separate tabs. Stop the server with Ctrl+C. The server listens on IPv4 loopback. Set the environment variable `Oakhaven__Port` to choose another port.

SQLite data and local data protection keys live under `App_Data` outside the web root. Set `Oakhaven__Data` to a different writable directory to start a separate site. Empty databases are seeded once. Changing code or restarting does not reset your pages. Stop the host before backing up the entire data directory.

## Try the publishing workflow

1. On Fixtures, change Opponent under Match. The draft preview uses the same Razor partial as the public route. Published shows the current visitor version.
2. Search for “parking” to open the Venue field. In Blocks add two text blocks and change their order. Save draft before switching pages. Unsaved edits are held only in the browser.
3. Reload the editor and the visitor site. Only the editor should show your changes. Publish page and refresh the visitor site.
4. On Fixtures choose Layout, select custom and enter an announcement. Publish and open [Visiting supporters](http://127.0.0.1:5188/fixtures/visiting). It inherits Fixtures' announcement. Home still has its own. Try hidden on the child.
5. Add a page under Home. Choose Content page or Fixture. Its address returns 404 until it has been published. The sample navigation includes the root and published direct children. Deeper pages have their own URLs.

## Code map

- `Content/Definitions.cs` declares shared and type-specific fields. Stable keys store values. Changing a label, group or order does not move data. The UI lists groups in declaration order and places SEO last.
- `Content/ContentService.cs` handles revisions, publication and inherited announcements. Each save appends a revision. The published pointer only changes on publication. A stale version returns HTTP 409.
- `Storage/SiteDb.cs` contains the EF Core context and SQLite baseline migration. Establish provider-specific migration tooling and a model snapshot before evolving the schema.
- `Pages/Admin.cshtml` renders the form. `Pages/Shared/_Website.cshtml` explicitly chooses which properties appear on the website.

## Verify

With Python 3.10+ and the .NET SDK, run `python tests/smoke.py` here. The check publishes to a temporary directory, uses an isolated port and database, restarts the host and removes only its own test data.

## Development priorities

1. Staff authentication, publishing permissions, audit and conflict recovery before any shared deployment. Add revision history and restore using the stored revisions.
2. Extend the announcement to ordered, typed section instances with scoped overrides. Add a non-routable menu type and reusable field editors. Keep the HTML prototypes as design references.
3. Run the same publication checks against SQL Server, PostgreSQL and MySQL before expanding the persistence model. Then add collections, dynamic profiles, media, website search, member identity and apps.

This slice has no production login, automatic draft recovery, deletion or restore UI. It uses a single site, fixed routes after creation, a single inherited announcement and text-only content blocks. The fixture example is one page of data. A collection is the next step for many fixtures.


## Design references

[CMS design](docs/CMS-Design.md) · [Original prototype](docs/cms-prototype.html) · [Properties review](docs/cms-properties-review.html)
