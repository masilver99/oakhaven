# Oakhaven developer guide

Oakhaven's Phase 2 API runs inside an ASP.NET Core application. A host registers content definitions and trusted modules at startup. Editors work with revisions. Razor views decide which published values reach visitors. This guide uses the projects in this repository and the .NET 10 runtime. Portside requires separate [staff and member accounts](../README.md#create-local-accounts). Keep it on loopback.

[First extension](#add-a-callout-to-portside) · [Packages](#build-a-site-from-the-packages) · [Registration](#registration-reference) · [Reading data](#reading-published-data) · [Rendering](#razor-views) · [Writes](#authoring-and-publication) · [Upgrades](#check-an-upgrade)

## Add a callout to Portside

Start at the repository root. Use a fresh data directory for experiments because the host migrates the selected database on startup. Use the default SQLite configuration in a clean PowerShell session.

Create `src/Oakhaven.Web/CalloutModule.cs`. This example adds a widget with its own validation and a section that accepts two instances. It reuses Portside's panel template.

```csharp
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.AspNetCore;
using Oakhaven.Core;

namespace Oakhaven.Web;

public sealed class CalloutModule : IOakhavenModule
{
    public string Key => "sample.callouts";
    public Version Version => new(1, 0);

    public void Register(PageDefinitionsBuilder cms, IServiceCollection services)
    {
        cms.Widget<string>("sample.callout", "Callout", "/Pages/Shared/_Callout.cshtml",
            [new("message", "Message", "Text", "textarea", Required: true)],
            data => data.Value("message"),
            message => message.Length > 240 ? "Use at most 240 characters." : null);
        cms.Section("sample.alerts", "Alerts", "/Pages/Shared/_Panel.cshtml",
            ["sample.callout"], maximum: 2);
    }
}
```

Create `src/Oakhaven.Web/Pages/Shared/_Callout.cshtml`. Razor encodes the message as text.

```cshtml
@model string
<p class="widget notice">@Model</p>
```

Replace the existing `AddOakhaven` call in [Program.cs](../src/Oakhaven.Web/Program.cs) with this single registration.

```csharp
builder.Services.AddOakhaven(Portside.Register, new RosterModule(), new CalloutModule());
```

```powershell
$demo = Join-Path ([IO.Path]::GetTempPath()) ("oak-demo-" + [guid]::NewGuid())
$env:Oakhaven__Data = $demo
dotnet run --project src/Oakhaven.Web -- --create-staff editor@example.test
./run.ps1 -Data $demo -Port 5190
```

1. Open [Fixtures in the editor](http://127.0.0.1:5190/admin/2) on the freshly seeded site. Choose **Layout → Above content → Alerts**, add the section, then add a **Callout** widget. Choose **This page only**.
2. Save a draft with an empty message. Publication should identify the missing field. Try a 241-character message to exercise the module validator.
3. Enter `Gates open at noon` and publish. Check [the public page](http://127.0.0.1:5190/fixtures). The section renders through the host panel, which delegates the widget markup to the new partial.
4. Stop the host with Ctrl+C and close the demo PowerShell session to clear the data path override. If you remove the example, use a separate data directory next time. Its manifest now contains the sample keys.

For a module already built and exercised by the solution, follow [RosterModule](../src/Oakhaven.Web/RosterModule.cs) through [the website partial](../src/Oakhaven.Web/Pages/Shared/_Website.cshtml) and [HTTP tests](../tests/smoke.py).

## Build a site from the packages

A site outside this repository references the Oakhaven packages instead of the projects. Every package in a release shares one version. Reference matching versions, because alpha releases do not upgrade databases.

```powershell
dotnet pack Oakhaven.slnx -c Release -o artifacts/packages
```

This writes a `.nupkg` and a `.snupkg` symbol package for each library into the ignored `artifacts/packages` folder. Set `-p:Version=0.1.0-alpha.2` to stamp another release; the default comes from [Directory.Build.props](../Directory.Build.props). The Portside host and the test projects are never packed. In the site, add a `NuGet.config` with that folder as a package source, then reference `Oakhaven.Hosting`, one persistence provider and any optional modules such as `Oakhaven.StarterKit`. Razor views compile into the assemblies. The editor's CSS, scripts and icons arrive as static web assets served from `/`.

NuGet caches a package by ID and version. If you repack the same version, a site keeps restoring the old copy until you clear it with `dotnet nuget locals global-packages --clear` or raise the version. [package_check.py](../tests/package_check.py) builds two sites from the packages, with and without `Oakhaven.Hosting`, and checks their pages, assets, sign-in and protected editor.

### Host a site

`Oakhaven.Hosting` supplies staff and member sign-in, invitations, password recovery, account mail, media storage, backup and the request pipeline. A complete `Program.cs`:

```csharp
using Oakhaven.AspNetCore;
using Oakhaven.Hosting;
using Oakhaven.Persistence.Sqlite;

if (SiteCommand.Parse(args) is not { } command) return;
var builder = WebApplication.CreateBuilder(command.HostArguments);
var data = Path.Combine(builder.Environment.ContentRootPath, "App_Data");
builder.AddOakhavenHosting(data);
builder.Services.AddOakhaven(MySite.Register);
builder.Services.Configure<AdminOptions>(admin => admin.SiteName = "My site");
builder.Services.AddOakhavenSqlite(Path.Combine(data, "site.db"));

var app = builder.Build();
if (!await app.InitializeOakhavenAsync(command, MySite.SeedPages)) return;
app.UseOakhavenHosting();
app.MapOakhavenModules();
app.MapRazorPages();
app.Run();
```

The site adds `/Pages/Shared/_Website.cshtml` and `/site.css`. It can override `_MemberHub`, `_Search` and `_AccessDenied` with partials of the same name in its own `Pages/Shared`. To replace media storage or mail delivery, register another `IMediaFiles` or `IAccountMail` after `AddOakhavenHosting`.

| Command | Result |
| --- | --- |
| `--create-staff <email>`, `--create-member <email>` | Reads a password and creates an account. Staff only works before the first administrator exists. |
| `--suspend-staff <email>`, `--suspend-member <email>` | Suspends an account and ends its sessions. |
| `--backup <new.zip>`, `--restore <backup.zip>` | See [backup and restore](Architecture.md#backup-and-restore). |
| `--manifest`, `--check-manifest <previous.json>` | See [checking definition changes](#check-an-upgrade). |

Settings are read from configuration: `Oakhaven:PublicUrl`, `Oakhaven:Port`, `Oakhaven:Smtp` and `Oakhaven:OptionalStaffMfa`. Set `PublicUrl` and `Smtp` on any site that is not local. Without them, account links use `127.0.0.1` and mail is written to the data folder. The package does not limit who can connect. Portside adds its own loopback check. Behind a reverse proxy, call `UseForwardedHeaders` with the proxy's address before `UseOakhavenHosting`, so cookies are marked Secure.

### Build against the source

To change Oakhaven while building a site, check both repositories out side by side and let the site use project references when the source is there. Put this in the site's `Directory.Build.props`:

```xml
<Project>
  <PropertyGroup>
    <OakhavenRoot Condition="'$(OakhavenRoot)' == ''">$(MSBuildThisFileDirectory)../Oakhaven/</OakhavenRoot>
    <OakhavenVersion Condition="'$(OakhavenVersion)' == ''">0.1.0-alpha.2</OakhavenVersion>
    <UseOakhavenSource Condition="'$(UseOakhavenSource)' == '' and Exists('$(OakhavenRoot)Oakhaven.slnx')">true</UseOakhavenSource>
  </PropertyGroup>
</Project>
```

And this in its project file:

```xml
<ItemGroup>
  <Oakhaven Include="Oakhaven.Hosting;Oakhaven.Persistence.Sqlite;Oakhaven.StarterKit" />
</ItemGroup>
<ItemGroup Condition="'$(UseOakhavenSource)' == 'true'">
  <ProjectReference Include="@(Oakhaven->'$(OakhavenRoot)src/%(Identity)/%(Identity).csproj')" />
</ItemGroup>
<ItemGroup Condition="'$(UseOakhavenSource)' != 'true'">
  <PackageReference Include="@(Oakhaven)" Version="[$(OakhavenVersion)]" />
</ItemGroup>
```

Build with `-p:UseOakhavenSource=false` to check the site against the packages.

## Registration reference

The host calls `AddOakhaven` once, then selects one [database provider](Architecture.md#provider-configuration-and-trials). The host delegate runs first. Each [IOakhavenModule](../src/Oakhaven.AspNetCore/IOakhavenModule.cs) contributes definitions and services in argument order. Module keys are unique ignoring case. Module versions describe code releases. Changing a version does not migrate data.

`Build()` freezes the catalog and checks references. The host calls `ValidateOakhaven()` from a service scope to resolve each module's `RequiredServices` and locate registered Razor views. Keep constructors free of database queries so validation works before initialization. The host then calls `ISiteInitializer.Initialize` to migrate and check persisted data. Seed pages populate an empty site only.

| Task | Builder API | Result |
| --- | --- | --- |
| Register a page | `Page` or `PageWithView` | Adds title and meta description. The default partial is `/Pages/Shared/_Website.cshtml`. |
| Register shared data | `Content` | Creates a non-routable type with a separate editor name. |
| Limit children | `AllowChildren(parent, ...keys)` | Omitting the call leaves children unrestricted. Passing just the parent makes it a leaf. |
| Compose layouts | `Position`, `Section`, `Widget`, `Widget<T>` | The host supplies slots. Sections allow specific widgets. Typed bindings and validators run in application code. |
| Choose body blocks | `AllowBlocks(pageType, ...widgets)` | Editors stack these widgets in the page body under **Blocks**. Without the call, the page type has no body blocks and the tab is hidden. Removing an allowed block later needs a migration. |
| Define records | `Collection<T>` and `DynamicPage` | The collection supplies the model. A directory reserves its child URLs for record slugs. |
| Configure a module | `Settings<T>` | Declares defaults, a policy, binding, optional validation and a post-commit callback. |
| Grant website audiences | `MemberGroup(key, label)` | Registers an approved group that staff can grant and page rules can name. Re-registering the same key and label is allowed. |
| Mount an app | `ReserveRoute(prefix)` | Keeps the content tree out of the prefix. Startup fails if a stored page conflicts. `/admin`, `/members`, `/search` and `/media` are always reserved. |

Use stable keys for stored definitions. Labels and group captions can change. A [PropertyGroup](../src/Oakhaven.Core/Fields.cs) reuses field definitions across owners. Values remain independent. See the [field reference](Architecture.md#reusable-fields-and-property-groups) for choice IDs, numeric bounds, references, links and repeated rows. Keep bindings pure and handle missing values because previews may contain incomplete drafts.

The optional [StarterKit](../src/Oakhaven.StarterKit/StarterContent.cs) provides `AddSharedNotice`, `AddQuotation` and `AddFaq`. Allow the corresponding widget keys on your sections or in `AllowBlocks`.

A block is an ordinary widget, so one registration serves both the body and layout sections:

```csharp
cms.Widget("text", "Text", "/Pages/Shared/_TextWidget.cshtml", [
    new("heading", "Heading", "Text"),
    new("body", "Body", "Text", "richtext", Required: true)
]);
cms.AllowBlocks("standard", "text", "quote", "faq");
``` A separate Razor class library can use the same project layout and ship its own partials.

## Reading published data

Resolve these scoped services through constructor injection or Razor `@inject`. Keep scoped readers out of singleton module fields.

| Service | Use |
| --- | --- |
| `IPublishedPages.Get(path)` | Resolve a literal or dynamic page. A missing page returns null. Honor `RedirectPath` for historical slugs. |
| `IPublishedContent.Get(id, type)` | Read published non-routable fields with a type check. |
| `IPublishedPageStore.ResolveLink(value)` | Resolve a stored internal ID or external URL. Omit unavailable destinations. |
| `IPublishedCollections.Open<T>(key)` | Open a collection with the exact model type declared at registration. |
| `IPublishedRecords` | Read raw published collection rows when implementing a custom projection. |
| `ISiteSettings.Get<T>(key)` | Read effective settings with site overrides applied. |
| `Html.CmsImageAsync(value, cssClass, sizes, crop)` | Render a `media` field as an image when the visitor may see the asset, with `width`, `height` and a `srcset` of resized copies. Pass `sizes` when the image is narrower than the window, such as `"(min-width: 900px) 33vw, 100vw"`. Pass `crop` with a shape registered by `cms.ImageCrop("card", "Player card", 1, 1)` to fill it around the editor's focus point, and put `@Html.CmsCropStyles()` in the template's head; without that link the image shows whole and uncropped. An unregistered crop name throws. Crop keys use letters, digits, `-` and `_`. Give `sizes` the width of the box: it is scaled for the wider image the browser draws. `IMediaLibrary.Get(id)` reads metadata; `MediaAsset.Url` is the protected address and `RenditionUrl(width)` a resized copy. |
| `IPageAuthoring.Move(id, version, parentId, segment)` | Move a branch. Old routed addresses redirect permanently. `IPublishedPages.Redirect(path)` resolves them. |
| `IPageAuthoring.MoveToTrash(id, version)` / `Restore(id)` | Take a branch off the website with its history kept, or bring it back. `Trash()` lists trashed branches. `DeleteForever(id)` removes a trashed branch and prunes staff scopes. Check `content.purge` first. |
| `RedirectAuthoring.Add(path, pageId)` / `Remove(path)` | Manage extra permanent redirects, for example when importing an old site. `List()` shows each redirect with its destination. |
| `IModuleSchema.Data` | Return the module's `DbContext` so `--backup` and `--restore` carry its tables. Every mapped property must be a CLR property, and module tables must not reference CMS tables by foreign key. |
| `ISiteSearch.Search(query, groups)` | Search published pages and records the given member groups can open. Pass `null` for an anonymous visitor. Replace the scoped service with an indexed implementation for large sites. Override `Pages/Shared/_Search.cshtml` to style `/search`. |

[PublishedCollection<T>](../src/Oakhaven.Delivery/PublishedCollections.cs) exposes `ById(Guid)`, `BySlug(string)` and `List(offset, count)`. The first two return null for missing published rows. A historical slug resolves to the current slug. List uses a zero-based offset and positive count, ordered by name and then ID. Each result carries `Id`, `Slug`, `Version` and `Model`. The typed projection does not expose the raw field dictionary unless the binding includes it.

Portside registers `PublishedCollection<Player>` as a scoped service. For multiple collections sharing a model type, inject `IPublishedCollections` and open the desired key explicitly. The model check happens even for an empty collection.

## Member apps

A module can own a complete member application below a reserved route. [Team Planner](../src/Oakhaven.TeamPlanner/TeamPlannerModule.cs) is the reference implementation.

- **Policies.** `options.AddMemberGroupPolicy(name, groups)` binds a policy to the member scheme. Put `[Authorize(Policy = ...)]` on each page model. Add a resource requirement and handler when a group grant alone is too broad, and call `IAuthorizationService.AuthorizeAsync(User, resource, policy)` before returning data. Return 404 for another team's resource.
- **Endpoints.** Override `IOakhavenModule.MapEndpoints` to map an API with `MapGroup(...).RequireAuthorization(policy)`. Paths containing `/api/` answer 401 or 403 rather than redirecting.
- **Current member.** Inject `ICurrentMember`, or call `HttpContext.GetMemberAsync()`, to read the member ID, email and current groups. `HttpContext.DecideAsync(AccessRequirement)` applies a page audience.
- **Shortcuts and tools.** `services.AddMemberApp(label, path, policy, isEnabled)` lists the app in the member hub when it is enabled and the policy passes. `services.AddAdminTool(label, path, policy)` adds a staff header link under `/admin/` and lists the tool in admin search. The page must enforce the same policy. Render the shared header with `<partial name="_AdminHeader" model='"/admin/your-tool"' />`.
- **Enablement.** Register a settings group with an enabled switch and return 404 from every route while it is off, after the policy runs. Keep the data.
- **Persistence.** Resolve `ModuleDatabase` and call `Configure(options, new ModuleMigrations(assembly, "__YourHistory"))`. Ship one context subclass and migration set for each provider in `ModuleDatabase.Provider` (`Sqlite`, `SqlServer`, `Postgres`, `MySql`). Register an `IModuleSchema` so startup migrates it. Generate migrations with `dotnet ef migrations add Name --context SqliteYourDb --output-dir Migrations/Sqlite --project <module> --startup-project <module>`, then repeat for each provider.

## Razor views

Import `Oakhaven.AspNetCore` and `Oakhaven.Delivery` in [the host's view imports](../src/Oakhaven.Web/Pages/_ViewImports.cshtml). A page partial takes `SiteView`. Read `Model.Content.Value("title")` for page data. On directory details, pattern-match `Model.CurrentRecord` against your registered model. Use `Model.DirectoryPath` when building links.

```cshtml
@if (Model.At("beside").Any())
{
    <aside>
        @await Html.CmsLayoutPositionAsync("beside", Model)
    </aside>
}
```

Render the page body with `@await Html.CmsBodyAsync(Model)`. It renders `Model.Body`, the bound blocks in editor order, each through its widget partial, and skips empty blocks. Render a `richtext` value with `@Html.CmsRichText(value)`, never `Html.Raw`.

The layout helper renders ordered sections from the resolved view. A section partial receives `SectionView` and calls `@await Html.CmsWidgetsAsync(Model)`. Each widget receives its typed model or `WidgetData`. A source-backed widget reads its published source through `WidgetData.Source`. Render only approved fields and keep partial paths in trusted code. Preview and delivery use these same helpers.

## Authoring and publication

Use [IPageAuthoring](../src/Oakhaven.Authoring/PageContracts.cs) for tree and draft operations. After `GetDraft`, pass the current draft number as the expected version to `Save` or `PublishLayout`. The latter releases layout changes while retaining working page edits. [IPagePreview](../src/Oakhaven.Delivery/Pages.cs) combines the working page with published ancestors and sources.

[RecordAuthoring.Save](../src/Oakhaven.Authoring/Records.cs) takes a collection key, record and publication flag. Use `Guid.Empty` and version zero for creation. For updates load the latest draft through `IRecordStore.Draft`. A draft rename leaves the public slug in place until publication.

[SiteSettings.Save](../src/Oakhaven.Authoring/SiteSettings.cs) writes only overrides and applies them immediately. Register a named ASP.NET Core policy for each group. See [settings](Architecture.md#extensible-site-settings) for reset, revision and callback behavior.

Check `ChangeStatus` on every write. Show validation errors, reject bad inputs and reload before reconciling a conflict. A stale version must never silently overwrite another editor's work. Trusted callers must enforce authorization themselves. Keep draft readers and preview endpoints away from public consumers. Portside uses the `Staff` policy for drafts and preview. Use [StaffPermissions](../src/Oakhaven.AspNetCore/StaffPermissions.cs) with `RequireAuthorization` or Razor Pages conventions for additional access. `StaffPermissions.Publish` covers content, layouts and records, `StaffPermissions.Settings` gates settings alongside each group policy, and `StaffPermissions.Manage` gates the staff directory. On pages combining draft and publish actions, check `User.CanPublish()` before any publish operation and hide the corresponding controls. After authenticating staff, use `User.AccessibleTree(authoring.Tree())` to check the requested node or creation parent and `User.CanManageCollection(key)` to gate collection operations. Check both resources for previews spanning a directory and a collection. Publishing requires both resource access and the publish permission. The host calls `identity.AddScope(entry.Scope)` after validating the staff account and stamp. A principal without any scope claims receives no branches or collections. Apply an explicit policy to every new protected endpoint. `AddOakhaven` defines the `Staff`, `Member` and staff permission policies and applies them to the editor's own pages under `/admin`, so a host cannot leave the editor open by omission. The host still registers the `Staff` and `Member` authentication schemes, signs principals in with a matching `directory` claim and protects its own pages. A host without a `Staff` scheme fails closed: editor requests return an error rather than content.

## Check an upgrade

Capture the baseline **from the deployed release** before changing code. Run the comparison with the candidate release. Use a path outside the source tree that survives switching releases. Both commands run view and module validation without migrating the site.

```powershell
$baseline = Join-Path ([IO.Path]::GetTempPath()) ("oak-" + [guid]::NewGuid() + ".json")
dotnet build src/Oakhaven.Web -c Release
dotnet run --project src/Oakhaven.Web -c Release --no-build -- --manifest |
    Set-Content -Encoding utf8 $baseline

# After switching to the candidate release
dotnet build src/Oakhaven.Web -c Release
dotnet run --project src/Oakhaven.Web -c Release --no-build -- --check-manifest $baseline
if ($LASTEXITCODE -ne 0) { throw "Oakhaven compatibility check failed" }
```

Exit 0 means the schema comparison passed. Exit 1 signals incompatibility or startup failure. Exit 2 reports command usage, file access or JSON parsing errors. Use a baseline produced by `--manifest`. The output excludes .NET bindings, callbacks and settings defaults.

The comparison protects persisted keys, field contracts, collection bindings, positions, section and widget versions, allowed widgets and instance limits. Removing a registered section can fail even if no editor has placed it. Back up the database and rehearse any required migration on a copy. Stored hierarchy, actual revisions, settings values and rendering still require startup and application tests. See [migration checks](Architecture.md#migrations-and-verification).

Run `dotnet test Oakhaven.slnx`, `python tests/smoke.py` and `python tests/package_check.py` from the root. The [full verification runner](../tests/verify.py) also requires three disposable server databases. [Architecture](Architecture.md) covers setup, implementation limits and recovery. [CMS design](CMS-Design.md) includes future features beyond this API.
