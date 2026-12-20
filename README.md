# Oakhaven

A local ASP.NET Core 10 Razor Pages proof of concept for editing and publishing a website. Run on a personal development machine. Anyone who can reach the server has editor access. Do not expose it through a proxy or tunnel.

Open [Oakhaven.slnx](Oakhaven.slnx) for the complete solution. The [architecture review](docs/Architecture.md) records the design findings, project boundaries, migration workflow and Phase 1 verification results.

**Building a site or module?** Follow the [developer guide](docs/Developer-Guide.md) to add a widget, query published records, render layouts and check an upgrade.

## Start

Install the .NET 10 SDK or a compatible later SDK with the .NET 10 ASP.NET Core runtime. First restore requires NuGet access or cached packages. On Windows double-click **Start-Oakhaven.cmd**, or run the launcher from this directory:

```powershell
./run.ps1                                   # port 5188, repository App_Data
./run.ps1 -Port 5190 -OpenBrowser           # another port, opens the editor
./run.ps1 -Data C:\sites\demo               # a separate site in its own folder
./run.ps1 -Provider Postgres -ConnectionString 'Host=...;Database=...'
Get-Help ./run.ps1 -Full                    # all options
```

`run.ps1` checks the SDK and port, then runs `dotnet run --project src/Oakhaven.Web`. An `Oakhaven__Port` or `Oakhaven__Data` already set in the shell is honoured when the matching parameter is omitted. Running `dotnet run --project src/Oakhaven.Web` directly works too.

Open [the editor](http://127.0.0.1:5188/admin) and [the visitor site](http://127.0.0.1:5188/fixtures) in separate tabs. Stop the server with Ctrl+C. The server listens on IPv4 loopback. Set the environment variable `Oakhaven__Port` to choose another port.

SQLite data and local data protection keys live under `App_Data` outside the web root. Running from source still uses the repository's original `App_Data`. A published host defaults to `App_Data` under its content root. Set `Oakhaven__Data` to a different writable directory to start a separate site. Empty databases are seeded once.

The host applies pending SQLite migrations at startup. **Before upgrading an existing site**, stop the host and back up the entire data directory. The migrations add the parent index and definition manifest, then make paths optional while preserving unique page URLs. Later migrations add settings history and collection records, revisions and routes. The optional routes migration is forward-only. Restore the backup to return to a page-only database.

## Try the publishing workflow

1. On Fixtures, change Opponent under Match. The draft preview uses the same Razor partial as the public route. Published shows the current visitor version.
2. Search for “parking” to open the Venue field. In Blocks add two text blocks and change their order. Save draft before switching pages. Unsaved edits are held only in the browser.
3. Reload the editor and the visitor site. Only the editor should show your changes. Publish page and refresh the visitor site.
4. On Fixtures choose Layout, select custom and enter an announcement. Publish and open [Visiting supporters](http://127.0.0.1:5188/fixtures/visiting). It inherits Fixtures' announcement. Home still has its own. Try hidden on the child.
5. Add a page under Home. Choose Content page or Fixture. Its address returns 404 until it has been published. The sample navigation includes the root and published direct children. Deeper pages have their own URLs.

6. Choose **Add content**, select **Shared notice** and enter a name. The URL field disappears. Enter a message and publish the notice. It stays in the editor tree without joining navigation. A site component can read its published fields through `IPublishedContent.Get(id, "notice")`. The notice appears only where you place a widget that references it.
7. Open Fixtures → **Layout**. Under **Beside content**, add a **Content panel**, then add **Text** and **Shared notice** widgets. Select your published notice. Move a widget up, save the draft and compare Draft with Published. Publish the page and open it on a narrow screen to see the panel below the body.
8. Try **Card grid** below the body or an **Announcement strip** above it. Sections can repeat and have their own order and editor label. New sections default to **This page and descendants**. Existing sections keep their original page-only behavior.
9. Publish a section on Home, then open Fixtures → **Layout**. Choose **Customize** and edit the text. Leave **This page only** selected. **Publish layout** updates Fixtures while Visiting supporters still follows Home. Change the scope to the branch and check the affected URLs before confirming. **Restore inheritance** discards the override.
10. On Visiting supporters, **Hide** an inherited section, then **Restore** it. Save or publish to persist the choice. The separate announcement setting keeps its existing inheritance rules.
11. On Fixtures, open **Tickets** and choose **On sale**. Set a starting price and enter zero remaining tickets. Try a price with three decimal places to see the validation message. Use **Related link** on the page and inside a Text widget. Give each a different destination and check both in Draft.

12. Choose **Add content → Shared links**. Add a row with a label and a published page or external destination. Add sublinks, reorder rows and publish. On a page or Text widget, choose the list under **Navigation → Shared links**. You can also add local rows there. Save a draft edit to the shared list and check that the page still shows its published links.

13. Open **Settings → Club identity**. Enable **Override Club name**, enter a name and save. Refresh the public site. Clear the override to follow the deployment default again. Review a prior version under **Revision history** and save it to restore its overrides.

14. Open **Database → Players → Add record**. Enter a name and URL segment. Save a draft, preview it, then fill in Position and publish. New databases include a **Players** page at `/players`. On existing sites, create and publish a **Player directory** page under Home first. The page's own URL becomes the base for player profiles.
15. Edit the directory in Content and choose **Preview as** to see your working layout with a published player. Change a player's URL segment and save a draft. The old URL keeps serving the published profile until you publish the rename, when it becomes a redirect.
16. Add **Frequently asked questions** in Content. Publish some questions, then add the matching widget to a Content panel and select your FAQ. This and the quotation and shared notice examples come from the [optional starter library](src/Oakhaven.StarterKit/StarterContent.cs).

## Code map

- [Section and widget contracts](src/Oakhaven.Core/Sections.cs) define layout registration and validation. See the [layout reference](docs/Architecture.md#page-sections-and-widgets).
- [Portside.cs](src/Oakhaven.Web/Portside.cs) registers the sample page types and supplies the initial content. [Core](src/Oakhaven.Core) owns the document and definition contracts.
- [Authoring](src/Oakhaven.Authoring) handles editing and publication. Each save appends a revision. Stale writes return HTTP 409. [Delivery](src/Oakhaven.Delivery) resolves published pages, navigation and inherited announcements.
- [EF Core persistence](src/Oakhaven.Persistence.EntityFrameworkCore) owns the model and transactions. SQLite, SQL Server, PostgreSQL and MySQL each have their own provider project, migrations and model snapshot.
- The [Razor library](src/Oakhaven.AspNetCore) contains the admin editor and public route handler. The host supplies [the website template](src/Oakhaven.Web/Pages/Shared/_Website.cshtml) for preview and published pages.

## Verify

From the repository root, run the following with the .NET SDK and Python 3.10+.

```powershell
dotnet build Oakhaven.slnx
dotnet test Oakhaven.slnx
python tests/smoke.py
```

The .NET tests cover application rules, assembly dependencies and temporary SQLite databases. The Python smoke check publishes the host to a temporary directory, uses an isolated port and database, restarts the host and removes only its own test data.

For the complete four-engine check, provision disposable test servers and run `python tests/verify.py`. See [provider configuration and test templates](docs/Architecture.md#provider-configuration-and-trials). Unconfigured server tests are explicitly skipped in a regular `dotnet test` run.

## Development priorities

1. Keep the Phase 1 foundation checks green. Review the [registration and compatibility rules](docs/Architecture.md#phase-1-developer-contract) before changing a definition.
2. Pin impact reviews to dependency versions before shared deployment. Establish revisioned hierarchy before introducing moves.
3. Require staff authentication, publishing permissions, private previews, audit and recovery before any shared deployment.

This slice has no production login, automatic draft recovery, deletion or restore UI. It uses a single site, fixed routes after creation, a single inherited announcement, scoped layout sections and text-only body blocks. The fixture example is one page of data. The Players collection demonstrates how a directory can serve many detail pages.


## Design references

[CMS design](docs/CMS-Design.md) · [Original prototype](docs/cms-prototype.html) · [Properties review](docs/cms-properties-review.html)
