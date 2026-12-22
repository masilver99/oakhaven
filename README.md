# Oakhaven

A local ASP.NET Core 10 Razor Pages proof of concept for editing and publishing a website. Run on a personal development machine. The editor requires a staff account. The member hub uses a separate account. Do not expose it through a proxy or tunnel.

Open [Oakhaven.slnx](Oakhaven.slnx) for the complete solution. The [architecture review](docs/Architecture.md) records the design findings, project boundaries, migration workflow and Phase 1 verification results.

**Building a site or module?** Follow the [developer guide](docs/Developer-Guide.md) to [build a site from the NuGet packages](docs/Developer-Guide.md#build-a-site-from-the-packages), add a widget, query published records, render layouts and check an upgrade.

## Start

Install the .NET 10 SDK or a compatible later SDK with the .NET 10 ASP.NET Core runtime. First restore requires NuGet access or cached packages.

### Create local accounts

The account commands create the schema in the selected database if it is empty. Use the same `Oakhaven__Data`, `Oakhaven__Provider` and connection settings as the running site. With no overrides they use the repository's local SQLite site.

From the repository root, replace the example email and run the first command to create the initial administrator. The second command is optional and grants access to the member hub only. Each prompts for a new password of 15–256 characters without echoing it. Choose different passwords even if you use the same email.

```powershell
dotnet run --project src/Oakhaven.Web -- --create-staff editor@example.test
dotnet run --project src/Oakhaven.Web -- --create-member fan@example.test
```

There are no default credentials. The staff setup command works only when there are no active staff accounts.

### Invite and manage staff

Sign in as an administrator and open [Staff](http://127.0.0.1:5188/admin/staff) in the editor. Enter the recipient’s email, select a role and choose **Send invitation**.

| Site role | Access |
| --- | --- |
| Editor | Create and edit drafts, including database records, and preview content |
| Publisher | Editor access plus publishing content, layouts and records |
| Administrator | Publisher access plus settings, staff invitations, roles and account status |

For an Editor or Publisher, choose **Whole site** or **Selected branches and collections**. Choose at least one branch or collection when restricting access. The same role applies to every selection. Administrators always have whole-site access.

- Select **Fixtures** to include the Fixtures page and all current and future descendants. This leaves Home and Players outside the editor.
- Select the **Players** collection alone to open directly in Database and manage player records. Selecting a directory page alone grants access to the page layout and content.
- Select both the **Players** branch and collection to preview record drafts under that directory and choose sample records in the page editor.

Scope controls staff authoring. Published content stays visible to visitors, and publishing a shared item or a record can affect every page that displays it.

By default, open the invitation in the configured data directory under `mail` (normally `App_Data/mail`). Staff invitations and member verification use the same SMTP configuration described below. The recipient opens the link on the machine running Oakhaven, chooses a password and signs in at `/admin/login`. The invitation fixes the email and role. It works once and expires after 24 hours. Revoke it from **Pending invitations** or send a replacement to the same address to invalidate the old link.

Use **Accounts** to change a role or scope, suspend staff or restore access. Changes invalidate that account’s sessions on its next protected request and cancel its outstanding invitations. At least one active administrator must remain. The console also accepts `--suspend-staff` or `--suspend-member` with the account email. Staff and member access are independent.

### Staff sign-in and recovery

**MFA is required by default.** For a local test run, start the site with `./run.ps1 -OptionalStaffMfa`. All active staff, including those already enrolled, can choose **Sign in with password** or **Sign in with MFA**. Password-only sign-ins appear in audit history and expire when the host stops. Restart normally to require MFA again. For direct hosting, the equivalent setting is `Oakhaven__OptionalStaffMfa=true`. Remove that override before restarting normally. Keep this option off outside local testing.

Each staff account must enroll on its first MFA sign-in. Keep a backup of the database and the matching data protection keys together, outside the web root.

1. Enter your staff email and password at [Staff sign in](http://127.0.0.1:5188/admin/login).
2. Add the displayed setup key to an authenticator app as a time-based account. Enter the current six-digit code within five minutes.
3. Store the ten backup codes privately, separately from the authenticator. They appear once. Use **Continue to Oakhaven** to finish.

For later sign-ins, enter a fresh app code or one unused backup code after your password. If you lose your device, select **Use a backup code to replace my authenticator and backup codes** before submitting a backup code. Finish enrollment with the replacement device. This invalidates the old authenticator, all old backup codes and previous sessions. Losing both the authenticator and all backup codes leaves no self-service recovery path. Keep a second administrator available.

Use [Forgot your staff password?](http://127.0.0.1:5188/admin/recovery) to request a single-use link valid for 30 minutes. Check the private mail pickup directory or configured mailbox. A successful reset ends existing staff sessions, cancels pending invitations issued by the account and keeps MFA enabled. Website member credentials remain separate.

Administrators can open **Staff → Audit history** to review sign-ins, unsuccessful attempts, account recovery, invitations, access changes and editorial activity. Events are ordered newest first in groups of 50.

### Register a website member

Start the site, then open [Create a member account](http://127.0.0.1:5188/members/register) or follow the link from member sign-in. Enter your email. In the default local setup, open the newest text file in `App_Data/mail` under your configured data directory. Open its link on the same machine and port, choose a password, then sign in. The link is valid for one hour and can be used once. Wait one minute before requesting a replacement.

Forgot your password? Use [Forgot your member password?](http://127.0.0.1:5188/members/recovery) on member sign-in. The emailed link is valid for 30 minutes and can be used once. A reset signs the member out everywhere.

Treat pickup files as private credentials. Keep the data directory outside the web root and delete test messages after use. Local pickup simulates email delivery. It does not establish ownership of a real mailbox. For optional SMTP delivery see [member verification](docs/Architecture.md#member-verification). Public enrollment only grants member access. After initial setup, staff enrollment requires an administrator invitation.

### Manage members and private pages

As an administrator, open **Members** in the editor header. Search for a member, tick **Coaches** (optionally with an expiry date) and save. The change applies on that member's next request. **Suspend** ends their sessions. Website members never gain CMS rights, and staff accounts never open restricted pages.

To restrict a page, open it in Content and choose the **Access** tab. Pick *Signed-in members* or *Members in any of these groups*, then publish. Every descendant inherits the rule, and dynamic record pages follow their directory. New sites include **Club room** (members only) and **Club room → Coaching notes** (Coaches only) as examples. Existing sites keep their current content, so add your own rules.

The search box in the website header opens `/search`. Results include only published pages and players the visitor can open, so Coaching notes appears only for members in Coaches. `/search` and `/media` are now reserved routes. If an existing site has a page at either, startup stops and reports the conflict. Page moves are not available yet, so keep the previous version for that site until the page is handled.

### Try Team Planner

1. Give a verified member the **Coaches** group under **Members**.
2. Open **Team Planner** in the editor header. Add a team, tick that coach and some published players, and save.
3. Sign in as the member and open the [member hub](http://127.0.0.1:5188/members). Choose **Team Planner**, schedule a practice and mark players **In** or **Out**.
4. Remove the Coaches group and reload. The planner now returns *Access denied* while the member stays signed in. Under **Settings → Team Planner**, override *Team Planner enabled* to *No*. The planner, its practice links and its API return 404 for everyone. Reset the group to bring it back with attendance intact.

### Launch the site

On Windows double-click **Start-Oakhaven.cmd**, or run the launcher from this directory:

```powershell
./run.ps1                                   # port 5188, repository App_Data
./run.ps1 -Port 5190 -OpenBrowser           # another port, opens the editor
./run.ps1 -Data C:\sites\demo               # a separate site in its own folder
./run.ps1 -Provider Postgres -ConnectionString 'Host=...;Database=...'
Get-Help ./run.ps1 -Full                    # all options
```

`run.ps1` checks the SDK and port, then runs `dotnet run --project src/Oakhaven.Web`. An `Oakhaven__Port` or `Oakhaven__Data` already set in the shell is honoured when the matching parameter is omitted. Running `dotnet run --project src/Oakhaven.Web` directly works too.

Open [the staff editor](http://127.0.0.1:5188/admin), [the member hub](http://127.0.0.1:5188/members) and [the visitor site](http://127.0.0.1:5188/fixtures) in separate tabs. Stop the server with Ctrl+C. The server listens on IPv4 loopback. Set the environment variable `Oakhaven__Port` to choose another port.

SQLite data and local data protection keys live under `App_Data` outside the web root. Running from source still uses the repository's original `App_Data`. A published host defaults to `App_Data` under its content root. Set `Oakhaven__Data` to a different writable directory to start a separate site. Empty databases are seeded once.

The host creates the schema at startup. **Oakhaven is in alpha and does not upgrade existing databases.** Each provider has a single `Initial` migration that schema changes are folded into, so a database made by an earlier build fails at startup once the schema changes. Delete the data directory, or point `Oakhaven__Data` at a new one, and start again. The Team Planner tables keep their own migration history.

## Try the publishing workflow

1. On Fixtures, change Opponent under Match. The draft preview uses the same Razor partial as the public route. Published shows the current visitor version.
2. Search for “parking” to open the Venue field. In **Blocks** add a **Text** block and a **Quotation**, then move one up. Format the text with a subheading, a list and a link to another page. Save draft before switching pages. Unsaved edits are held only in the browser.
3. Reload the editor and the visitor site. Only the editor should show your changes. Publish page and refresh the visitor site.
4. On Fixtures choose Layout, select custom and enter an announcement. Publish and open [Visiting supporters](http://127.0.0.1:5188/fixtures/visiting). It inherits Fixtures' announcement. Home still has its own. Try hidden on the child.
5. Add a page under Home. Choose Content page or Fixture. Its address returns 404 until it has been published. The sample navigation includes the root and published direct children. Deeper pages have their own URLs.

6. Open the **☰** menu beside Home in the content tree, choose **Add child…** and select **Shared notice** and enter a name. The URL field disappears. Enter a message and publish the notice. It stays in the editor tree without joining navigation. A site component can read its published fields through `IPublishedContent.Get(id, "notice")`. The notice appears only where you place a widget that references it.
7. Open Fixtures → **Layout**. Under **Beside content**, add a **Content panel**, then add **Text** and **Shared notice** widgets. Select your published notice. Move a widget up, save the draft and compare Draft with Published. Publish the page and open it on a narrow screen to see the panel below the body.
8. Try **Card grid** below the body or an **Announcement strip** above it. Sections can repeat and have their own order and editor label. New sections default to **This page and descendants**. Existing sections keep their original page-only behavior.
9. Publish a section on Home, then open Fixtures → **Layout**. Choose **Customize** and edit the text. Leave **This page only** selected. **Publish layout** updates Fixtures while Visiting supporters still follows Home. Change the scope to the branch and check the affected URLs before confirming. **Restore inheritance** discards the override.
10. On Visiting supporters, **Hide** an inherited section, then **Restore** it. Save or publish to persist the choice. The separate announcement setting keeps its existing inheritance rules.
11. On Fixtures, open **Tickets** and choose **On sale**. Set a starting price and enter zero remaining tickets. Try a price with three decimal places to see the validation message. Use **Related link** on the page and inside a Text widget. Give each a different destination and check both in Draft.

12. Open the **☰** menu beside Home, choose **Add child…** and select **Shared links**. Add a row with a label and a published page or external destination. Add sublinks, reorder rows and publish. On a page or Text widget, choose the list under **Navigation → Shared links**. You can also add local rows there. Save a draft edit to the shared list and check that the page still shows its published links.

13. Open **Settings → Club identity**. Enable **Override Club name**, enter a name and save. Refresh the public site. Clear the override to follow the deployment default again. Review a prior version under **Revision history** and save it to restore its overrides.

14. Open **Database → Players → Add record**. Enter a name and URL segment. Save a draft, preview it, then fill in Position and publish. New databases include a **Players** page at `/players`. On existing sites, create and publish a **Player directory** page under Home first. The page's own URL becomes the base for player profiles.
15. Edit the directory in Content and choose **Preview as** to see your working layout with a published player. Change a player's URL segment and save a draft. The old URL keeps serving the published profile until you publish the rename, when it becomes a redirect.
16. Add **Frequently asked questions** in Content. Publish some questions, then add the matching widget to a Content panel and select your FAQ. This and the quotation and shared notice examples come from the [optional starter library](src/Oakhaven.StarterKit/StarterContent.cs).
17. Open a page you added and choose **Move to Trash**. It leaves the website, search and the sitemap at once, with its descendants. If a published page, shared links list, setting or player still links to it, the editor names them so you can remove the link first. Open **Trash** in the header and choose **Restore** to bring the branch back as it was. A page in Trash keeps its URL, so you cannot reuse that address until you restore it.
18. Open [/sitemap.xml](http://127.0.0.1:5188/sitemap.xml). It lists published public pages and player profiles only. Members-only pages, drafts, shared content and Trash never appear. `/robots.txt` points crawlers to it.
19. Open a page you added, expand **Location** under Properties, choose another parent or URL segment and select **Move**. Its descendants move too, and the old address redirects permanently to the new one, query string included. If the new parent changes who can open the branch, the editor shows both audiences and asks you to confirm.
20. Open **Media** in the editor header and upload a JPEG, PNG, GIF, WebP or PDF of up to 10 MB with alternative text. It starts as a draft that only staff can see. Publish it, then choose it under **Media → Image** on a content page and publish the page. Member managers can limit a file to signed-in members or groups. A file that published content still uses cannot be unpublished or deleted. Use List, Grid or Large to browse. Create nested folders and drag a file to a folder or change its folder in the inspector. Enter comma-separated tags and filter by Any, All or Untagged. Use **Choose image** on a content page to search the full image library. Select a file to inspect its size, open the original and edit title, description or alt text. Search by name, description, title, alt text or camera. **More filters** includes dimensions, capture dates and missing alt text. Pages serve JPEG and PNG images as smaller WebP copies that suit the screen, made on first view without the camera's location data.
21. As an administrator, open **Trash** and type a branch's title to **Delete forever**. Its drafts, history and redirects are gone; only a backup brings it back. Under **Redirects**, add an old address such as `/2024-season` that points at a published page, or remove one nobody needs. Moves add redirects automatically.
22. Stop the site and run `dotnet run --project src/Oakhaven.Web -- --backup portside.zip`. The archive holds the database, media files and the keys that protect sessions and authenticator secrets, so keep it private. To restore it, point `Oakhaven__Data` (or the connection string) at an empty location and run `-- --restore portside.zip`. The backup can come from another database provider.

## Code map

- [Section and widget contracts](src/Oakhaven.Core/Sections.cs) define layout registration and validation. See the [layout reference](docs/Architecture.md#page-sections-and-widgets).
- [Portside.cs](src/Oakhaven.Web/Portside.cs) registers the sample page types and supplies the initial content. [Core](src/Oakhaven.Core) owns the document and definition contracts.
- [Authoring](src/Oakhaven.Authoring) handles editing and publication. Each save appends a revision. Stale writes return HTTP 409. [Delivery](src/Oakhaven.Delivery) resolves published pages, navigation and inherited announcements.
- [EF Core persistence](src/Oakhaven.Persistence.EntityFrameworkCore) owns the model and transactions. SQLite, SQL Server, PostgreSQL and MySQL each have their own provider project, migrations and model snapshot.
- The [Razor library](src/Oakhaven.AspNetCore) contains the admin editor and public route handler. The host supplies [the website template](src/Oakhaven.Web/Pages/Shared/_Website.cshtml) for preview and published pages.
- [Hosting](src/Oakhaven.Hosting) contains staff and member sign-in, invitations, recovery, account mail, backup and startup. Every site shares it.

## Verify

From the repository root, run the following with the .NET SDK and Python 3.10+.

```powershell
dotnet build Oakhaven.slnx
dotnet test Oakhaven.slnx
python tests/smoke.py
python tests/package_check.py
```

The .NET tests cover application rules, assembly dependencies and temporary SQLite databases. The package check packs every library with a unique version, builds two separate sites from those packages alone and checks that they serve pages, sign staff in and keep the editor closed to anonymous visitors. It needs nuget.org access for third-party packages. The Python smoke check publishes the host to a temporary directory, uses an isolated port and database, restarts the host and removes only its own test data.

For the complete four-engine check, provision disposable test servers and run `python tests/verify.py`. See [provider configuration and test templates](docs/Architecture.md#provider-configuration-and-trials). Unconfigured server tests are explicitly skipped in a regular `dotnet test` run.

## Development priorities

1. Keep the Phase 1 foundation checks green. Review the [registration and compatibility rules](docs/Architecture.md#phase-1-developer-contract) before changing a definition.
2. Pin impact reviews to dependency versions before shared deployment. Establish revisioned hierarchy before introducing moves.
3. Define audit retention, independent log storage and operator-assisted recovery before any shared deployment.

This slice has no production deployment or automatic draft recovery. Backups are full snapshots taken from the command line. It uses a single site, fixed routes after creation, a single inherited announcement, scoped layout sections and text-only body blocks. The fixture example is one page of data. The Players collection demonstrates how a directory can serve many detail pages.


## Design references

[CMS design](docs/CMS-Design.md) · [Original prototype](docs/cms-prototype.html) · [Properties review](docs/cms-properties-review.html)
