# Oakhaven architecture review and solution boundaries

**Decision, December 2026.** Keep one ASP.NET Core 10 process and one primary store. Organize the CMS as a modular monolith with separate application assemblies for authoring and delivery. Keep site definitions, sample data and public markup in the host. Use EF Core for the current relational implementation, with migrations owned by each provider. Phase 1 selected EF Core after exercising SQLite, SQL Server, PostgreSQL and MySQL with the same publishing model. SQLite remains the default.

This review covers the runnable proof of concept at `d19c530` against the [CMS design](CMS-Design.md), especially sections 3–7. The HTML prototypes illustrate proposed behavior. They provide no evidence of server-side persistence, identity or permissions.

## Findings in order of risk

| Priority | Evidence from the original implementation | Consequence and decision |
| --- | --- | --- |
| Before shared access | `Program.cs:23–37` restricted requests to loopback and served both Razor endpoints. `Pages/Admin.cshtml.cs:17–66` had no staff policy. | Anyone with access to the host can edit, preview and publish. Keep the host local. Separate the published reader from authoring now. Require staff authentication, resource policies, audit and private preview sessions before opening access. Section 6 also requires distinct member identities. |
| Before another editor or write path | `Content/ContentService.cs:6–85` exposed tracked nodes, arbitrary revisions, publishing, public queries and seed data through one service. `Pages/Admin.cshtml.cs:24–66` owned validation and caught EF exceptions. | Another consumer could skip publishing rules or read a draft. Move rules into authoring, put atomic writes behind its store, and expose a separate published query interface to the visitor endpoint. Keep the common Razor renderer. |
| Before evolving storage | `Storage/SiteDb.cs:27–56` combined model and hand-written SQLite migration. The SQL declared a unique path constraint and lacked the parent index expected by EF. There was no model snapshot. | An incorrectly scaffolded baseline could recreate tables or target nonexistent indexes. Keep the original migration ID and SQL, map the existing constraint, add the missing index in its own migration, and compare the snapshot in tests. |
| Before adding content types | `Content/Definitions.cs:9–27` exposed mutable global arrays. `Storage/SiteDb.cs:8–16` required a unique path on every item. `Pages/Shared/_Website.cshtml` selected fixture markup. | Moving the fixture example into the framework would couple every installation to one site. Register page schemas explicitly in the host. Treat optional routing, compatible schema changes and typed rendering as pending design work. |
| Before expanding layouts | `Content/ContentService.cs:20–36` walked live ancestors for one announcement and assembled navigation from the root and its direct children. `Pages/Admin.cshtml.cs:54` passed unsaved values into that same query. | The current **Draft** preview actually follows section 4's **Page only** semantics for ancestors. Preserve this behavior. A real draft preview needs explicit dependency selection. Menus, layout instances, scope and independent releases need their own identities and revisions. |
| Before scaling | `Content/ContentService.cs:10–12,20–36` read full payloads for titles and loaded ancestors individually. `Pages/Admin.cshtml` evaluated the tree twice. Only `tests/smoke.py` exercised the app. | Read the tree once per editor request and use a path lookup on creation. Keep the small-site queries for now. Measure query counts, add projections and page the tree before large collections. Add focused tests under the HTTP suite. |

## Permanent project ownership

Open [Oakhaven.slnx](../Oakhaven.slnx). Each row lists the direct project references. The first three assemblies can be tested without ASP.NET Core, EF Core or a database.

| Project under `src/` | Responsibility | References within Oakhaven |
| --- | --- | --- |
| [Oakhaven.Core](../src/Oakhaven.Core) | Stable document shape, page definitions, registration and initialization contract | None |
| [Oakhaven.Authoring](../src/Oakhaven.Authoring) | Tree and draft models, creation and publishing rules, change results, authoring store contract | Core |
| [Oakhaven.Delivery](../src/Oakhaven.Delivery) | Published reads, path normalization, view composition, inherited announcement and preview contract | Core |
| [Oakhaven.Persistence.EntityFrameworkCore](../src/Oakhaven.Persistence.EntityFrameworkCore) | Relational mapping, revision serialization, transactions, conditional writes, published projections, initialization | Authoring, Delivery |
| [Oakhaven.Persistence.Sqlite](../src/Oakhaven.Persistence.Sqlite) | Provider setup, design-time context, migrations and model snapshot | Persistence.EntityFrameworkCore |
| [Oakhaven.AspNetCore](../src/Oakhaven.AspNetCore) | Razor Class Library, HTTP binding and result mapping, admin UI and assets, public route adapter, service registration | Authoring, Delivery |
| [Oakhaven.Persistence.SqlServer](../src/Oakhaven.Persistence.SqlServer) | SQL Server configuration, factory and migrations | Persistence.EntityFrameworkCore |
| [Oakhaven.Persistence.Postgres](../src/Oakhaven.Persistence.Postgres) | Npgsql configuration, factory and migrations | Persistence.EntityFrameworkCore |
| [Oakhaven.Persistence.MySql](../src/Oakhaven.Persistence.MySql) | Oracle MySQL configuration, factory and migrations | Persistence.EntityFrameworkCore |
| [Oakhaven.StarterKit](../src/Oakhaven.StarterKit) | Optional Razor library with reusable notices, FAQs and quotations | Core |
| [Oakhaven.Web](../src/Oakhaven.Web) | Executable host, local access restrictions, site configuration, Portside definitions, seed and public Razor partial | AspNetCore, StarterKit and the four provider projects |

**Dependency rules.** The application owns its store interfaces. Only persistence implementations use EF entities, transactions or provider exceptions. Keep authoring and delivery independent. Razor handlers use the application interfaces. The host selects implementations and can supply a different website without changing the application assemblies. [Module boundary tests](../tests/Oakhaven.IntegrationTests/ModuleBoundaryTests.cs) check compiled references. Assembly separation helps prevent accidental coupling. Authorization still belongs on every protected operation.

**Composition.** [Program.cs](../src/Oakhaven.Web/Program.cs) calls `AddOakhaven(Portside.Register, new RosterModule())` and one configured provider registration. Registration builds a read-only, ordered page catalog once. Duplicate keys including case variants, invalid keys and unsupported inputs fail at registration. Startup checks stored page type keys. Application services, stores and `SiteDb` are scoped. The host supplies the initial page path and site label through `AdminOptions`. The Razor library expects the host to supply `Pages/Shared/_Website.cshtml` for a `SiteView`.

**Future modules.** Add website search, media, membership and apps when their first use cases have defined contracts and tests. Keep staff and member policies separate. A custom app should reference only the contracts it needs and own its business data and migrations. Introduce a worker with the first durable job and an outbox with the first publication side effect that must survive process failure. The current solution contains no placeholder services for these features.

## Invariants and limits

- **Drafts and releases.** `IPageAuthoring` validates the registered fields and publishing prerequisites. Each save or publish appends a revision. A conditional update on the expected draft and the revision insert share a transaction. On a stale write the editor receives HTTP 409. A failed insert rolls back both pointers. Every publish currently advances the draft too. Separate release actions will need independent published-version checks.
- **Public reads.** `IPublishedPages` uses a store that joins only to the published pointer. Navigation and inherited announcements also use that store. `IPagePreview` accepts the working document supplied by the editor. Both paths use the same site template. No query parameter selects a public draft.
- **Stable data.** The original SQLite tables, integer IDs, revision numbers, timestamps, JSON property names and seed content remain compatible. On an empty store, the host supplies ordered seed pages in one transaction. Startup leaves existing pages alone. Stable seed keys for later site migrations remain open.
- **Routing.** Parent and path are fixed on the node. Moving a node would currently alter live structure. A nullable path and unique index support non-routable items. Introduce revisioned hierarchy and a separate route lookup before supporting moves, dynamic pages or redirects. Preserve immutable IDs when migrating.
- **Local operation.** Keep the loopback and Host checks, antiforgery, CSP and cache controls. There is one site, no staff identity and no production audit or recovery workflow. Never expose the sample through a reverse proxy or tunnel.

## Phase 1 developer contract

See the [developer guide](Developer-Guide.md) for a complete module walkthrough, the scoped APIs and the offline manifest check.

The host calls `AddOakhaven` once. A developer can supply trusted [IOakhavenModule](../src/Oakhaven.AspNetCore/IOakhavenModule.cs) instances after the registration delegate. Modules provide a unique key and version, contribute services and definitions during composition, and declare required service types. Startup resolves those services in a scope and checks each Razor partial before opening the database. Use standard DI lifetimes and hosted services for start and stop. Module activation, route mounts, app dependencies and independent app migrations belong to the later apps milestone.

```csharp
builder.Services.AddOakhaven(cms =>
{
    cms.Page("site.home", "Home");
    cms.PageWithView("site.article", "Article", "/Pages/Shared/_Article.cshtml",
        new Field("byline", "Byline", "Author", Required: true));
    cms.AllowChildren("site.home", "site.article");
    cms.AllowChildren("site.article");
    cms.Content("site.note", "Note", new Field("text", "Text", "Details"));
});
```

Page views accept a `SiteView`. The default partial is `/Pages/Shared/_Website.cshtml`. Omitted child rules preserve the original unrestricted behavior. An empty allowed list forbids children. The authoring service enforces declared child rules. The picker filters types by parent. A page needs a routed parent to supply its path prefix. A non-routable parent can contain other non-routable items when allowed.

## Reusable fields and property groups

Define a group once and spread its fields into any page, non-routable item or widget. Registration snapshots the fields and options. Each owner saves its own values. Groups with the same label appear together. Changing the group or its label leaves stored values intact. Field keys must be unique within each owner, including built-in page fields.

```csharp
var schedule = new PropertyGroup("Schedule",
    new("day", "Date", Input: "date", Required: true),
    new("start", "Local start", Input: "time"),
    new("access", "Access", Input: "choice",
        Options: [new("public", "Everyone"), new("club", "Members only")]));
cms.Page("event", "Event", [..schedule.Fields]);
cms.Content("session", "Session", [..schedule.Fields]);
cms.Widget("eventCard", "Event card", "/Pages/Shared/_EventCard.cshtml", [..schedule.Fields]);
```

The example assumes a host-provided card view. A choice label has no effect on permissions. See [Portside](../src/Oakhaven.Web/Portside.cs) for the working Related link group and its explicit Razor rendering.

[Field](../src/Oakhaven.Core/Fields.cs) maps a value type to its editor and validation rules. The built-ins are `text`, `textarea`, `date` (YYYY-MM-DD), `time` (HH:mm), `url` (absolute HTTP or HTTPS), `boolean`, `choice`, `integer` (signed 64-bit) and `decimal`. Supply `Hint` for help text. Choices store stable keys. Booleans store `true`, `false` or the empty string for an unset control. Numeric limits use inclusive `Minimum` and `Maximum`. Decimals use a period, up to 28 total digits and an optional fractional digit limit (`Scale`). The editor submits strings and the revision JSON preserves them across providers.

Drafts may omit required properties while the editor works. Titles and item names remain mandatory. Preview and writes reject malformed values. Publishing also checks required values. Removing choice IDs or tightening numeric limits requires migration. A manifest change triggers validation of historical values, so correct invalid legacy dates and times before upgrading. The field feature adds no tables. Media and record references depend on their respective registries and remain future work.

### Repeatable groups, references and destinations

```csharp
var links = new Field("links", "Links", "Navigation", "repeater", MaxRows: 12,
    Children: [
        new("label", "Label", Required: true),
        new("destination", "Destination", Input: "link", Required: true)
    ]);
cms.Content("navigation", "Shared links", links with { Required = true });
cms.Page("article", "Article", links,
    new("shared", "Shared links", "Navigation", "reference", TargetType: "navigation"));
```

Reuse the same fields in widget registration. Each repeater stores ordered JSON rows in its existing revision field. Read them with `Field.Rows(value)`. Each row has a stable nonempty GUID and a dictionary of declared values. Child keys are scoped to a row. Up to three repeater levels, 50 rows per group and 10,000 characters per serialized group are supported. Adding optional children is compatible. Removing children, requiring a new child, reducing a row limit or switching a reference type requires migration.

A reference stores the positive ID of a published item of the declared type. Use `Field.TryId` with `IPublishedContent.Get` for non-routable items or `IPublishedPageStore.ById` for pages. A link stores `page:ID` or an absolute HTTP or HTTPS address. Resolve it with `IPublishedPageStore.ResolveLink` and omit missing destinations. Preview and writes reject unavailable selections. Required rows and child values are checked at publication. References do not cascade publication. Keep rendering bounded when following references.

Portside demonstrates local links and shared lists on pages and Text widgets. Its header still uses the existing automatic page list. Shared list publication has no placement impact report yet. Access controls remain future work.

## Phase 2 start • optional routes

`Content` registers items without a page view, URL, SEO fields, blocks or layout. Each item has a revisioned editor name and its registered fields. Publication makes those fields available by ID and type through `IPublishedContent`. The internal name is excluded. The ordinary page reader and navigation exclude these items, even after publication. Portside registers a leaf type called Shared notice to demonstrate the workflow. The Shared notice widget renders the published message where an editor places it.

The four `OptionalRoutes` migrations make `Nodes.Path` nullable and replace the unique constraint with a unique index. SQL Server filters out null paths. SQLite rebuilds the table. Back up the database first. Downgrading requires restoring the backup because existing non-routable items have no valid page paths.

Run `dotnet run --project src/Oakhaven.Web --no-build -- --manifest` after a Debug build to emit the versioned JSON catalog without opening the store. Persisted definitions are compared at initialization. Renaming a label and adding an optional field are safe. Removing a type or field, switching its input or routing capability, or newly requiring a field stops startup. A deliberate migration must update the affected payloads and manifest together. On first adoption or a manifest change the initializer also checks stored child relationships, historical field keys and required live values. A failed check rolls back the manifest transaction. Schema migrations run first and remain applied.

Request logs use structured method, endpoint, status and trace fields. The response carries `X-Request-ID`. Unexpected failures return generic problem details with the same identifier, or abort a response already in progress. The application excludes raw exceptions, query strings, form values and SQL from these events. Startup records the selected provider and stage for initialization failures. Operational logs do not replace the future staff audit trail.

## Page sections and widgets

[Portside](../src/Oakhaven.Web/Portside.cs) registers layout positions, section templates and widgets during startup. Each page can own repeated instances in any registered position. Body blocks stay in **Blocks**. Sections are edited under **Layout**. New sections can propagate down the branch. The older announcement still follows its published ancestors.

| Section | Allowed widgets | Limit |
| --- | --- | --- |
| Content panel | Text, Quotation, Shared notice, Frequently asked questions | Five total, one shared notice |
| Card grid | Text, Quotation | Four |
| Announcement strip | Text, Shared notice | One |

### Adding a widget

Call the following from the host registration or a trusted module. Supply corresponding Razor partials and place the section in an existing position through the editor.

```csharp
cms.Widget<string>("club.callout", "Callout", "/Pages/Shared/_Callout.cshtml",
    [new("message", "Message", "Text", "textarea", Required: true)],
    data => data.Value("message"),
    message => message.Length > 240 ? "Use at most 240 characters." : null);
cms.Section("club.alerts", "Alerts", "/Pages/Shared/_Panel.cshtml",
    ["club.callout"], maximum: 2);
```

The callout partial receives `@model string`. The binding runs for incomplete drafts too. Make it total and side-effect free. Without a typed binding the partial receives `WidgetData`. A widget can declare a non-routable `sourceType` and read its published fields through `WidgetData.Source`. The editor lists published choices of that type. Missing and draft-only references block publication. A page publish never publishes the referenced item.

Section partials receive `SectionView` and render each widget with the registered view and bound model. Only application code chooses partial paths. The host template calls `Model.At(positionKey)` to render the ordered result. Adding a custom position also requires a slot in the host template. Empty sections and side columns are omitted. Rendering resolves repeated source references once per view.

Each revision stores optional `Sections` JSON with stable instance IDs, type keys, versions, positions, editor labels, widget settings and reference IDs. Explicit rank orders instances within each position, with stable ID as a tie-breaker. Unranked legacy entries retain array order. Legacy documents without this property remain valid. No database migration is needed for the section feature. The framework limits pages to 50 sections and checks instance IDs, versions, allowed widgets, setting names and limits before preview and save. Publication also enforces required fields and widget validators. Registration checks the manifest and stored revisions on definition changes. Rehearse an explicit data migration before changing incompatible types or versions. Unknown stored layouts fail startup with the original data preserved.

### Section inheritance and layout publication

[LayoutResolver](../src/Oakhaven.Core/LayoutResolver.cs) walks published ancestors from the root, skips page-only changes there and applies all local changes last. Preview uses the working document on the current page. An inherited section carries its source page, published revision, title and rank. An override retains the section ID and widget references. A hide marker removes that ID. Removing the local change resumes inheritance. Detached customizations survive and the editor flags them for review. A hide with no current source has no effect.

The editor defaults new sections to branch scope. Existing JSON without the scope flag remains local. Customizations and hides start page-only. Scope is independent for each change. For example, a page-only hide on Fixtures leaves Visiting supporters following Home. A branch hide on Fixtures removes the section from both pages.

**Publish page** releases the whole page. **Publish layout** requires an existing published page. It applies sections and the announcement to the live page body, then retains differing working content in a separate draft revision. Both writes and the optimistic pointer update share one transaction. No ancestor or referenced content is published. This uses the existing immutable page revisions and needs no schema change.

The editor requests a comparison of effective section order, widget configuration and announcement text for published descendants before either release. It confirms the affected paths when that list is nonempty. This is a point-in-time advisory comparison. The current page version is checked at commit, but a concurrent change to a different page can invalidate the list. Pin dependency revisions and enforce confirmation server-side before shared deployment.

## Extensible site settings

A trusted module or the host registers groups on the same builder as content. Each installation currently has one site per database. See [Portside](../src/Oakhaven.Web/Portside.cs) for the club identity group.

```csharp
cms.Settings<string>("club.footer", "Footer", "club.settings.edit",
    [new("credit", "Credit", "General", Required: true)],
    new Dictionary<string, string> { ["credit"] = "Club volunteers" },
    values => values["credit"],
    validate: credit => credit.Length > 80 ? "Use at most 80 characters." : null);
```

Read the effective value with `ISiteSettings.Get<string>("club.footer")` in a request scope. Defaults must be valid and can come from host configuration. Only register non-secret values suitable for an editor. The schema manifest excludes defaults and runtime callbacks. The public view chooses exactly which values to display. The admin workspace name still identifies the deployment.

Each group declares an ASP.NET Core authorization policy. Register it in the host. The settings workspace filters navigation and checks both reads and writes. Missing policies deny access. Portside explicitly allows its sample policy on the local demo. Require staff identity and real policies before shared use. Trusted in-process callers of the authoring service are responsible for authorization.

The `SiteSettings` migration adds `SettingRevisions` on all four providers. Writes apply immediately and append only the selected overrides. An explicit empty value differs from inheriting a default. The group key and revision number form the primary key. Stale saves return HTTP 409. The editor lists the latest 25 revisions. Reviewing a revision merges its overrides with today's defaults. Saving that selection or resetting the group creates a new revision. Startup validates the effective configuration and checks the manifest for incompatible field changes.

Bindings and validators must be deterministic and side-effect free. The optional `changed` callback runs synchronously in the writing process after commit. A failure produces a warning and leaves the saved revision intact. Durable events, distributed notifications and staff audit history remain future work.

## Collections and dynamic pages

The host registers a collection schema and a typed binding. A dynamic page type binds one collection to a Razor view. Creating a page instance chooses the directory path. Every record gets the same page layout and its own URL segment. See [RosterModule](../src/Oakhaven.Web/RosterModule.cs) for the working example.

```csharp
cms.Collection<Player>("players", "Players", [
    new("position", "Position", "Squad", Required: true),
    new("bio", "Biography", "Profile", "textarea")
], row => new(row.Name, row.Value("position"), row.Value("bio")));
cms.DynamicPage("roster", "Player directory", "players", "/Pages/Shared/_Website.cshtml");
```

The directory view reads published records through `PublishedCollection<Player>.List` and uses `SiteView.DirectoryPath` to build links. On a detail URL, `SiteView.CurrentRecord` contains the bound model. Bindings must handle incomplete drafts. The record editor previews a saved draft against a published directory. The directory editor can preview its working layout with one of the first 100 published records by name. The preview selection is never persisted.

The `Collections` migrations add `CollectionRecords`, `RecordVersions` and `RecordRoutes`. Records have stable GUIDs and independent draft and published revision pointers. Publishing reserves a collection-scoped slug in the same transaction as the revision write. Historic slugs stay reserved for the same record and redirect to the current published slug. A draft rename leaves public routes untouched. Literal pages resolve first. Directory pages reserve all direct child paths. Removing a collection, rebinding a directory or changing stored field contracts requires migration.

The Database workspace searches by name or URL segment and pages results in groups of 20. Collection definitions are developer-owned. Manager-defined schemas, record reference pickers, saved views, field permissions, record deletion and multilingual routing remain future work. Like the rest of the local authoring demo, Database requires staff authorization before shared deployment.

## Optional starter content and widgets

Reference `Oakhaven.StarterKit` from the host and import its namespace. Call any of `cms.AddSharedNotice()`, `cms.AddQuotation()` and `cms.AddFaq()`. Allow the corresponding widget keys `notice`, `quote` and `faq` on the desired sections. The notice and FAQ registrations include non-routable content types. Quotation uses local widget fields. Razor partials ship in the library. Core has no dependency on it. Existing Portside notice and quotation keys are unchanged. As with other definitions, migrate stored usages and the manifest before removing a deployed registration.

## Migrations and verification

The first migration remains `20261219000000_Initial`. SQLite then adds `IX_Nodes_ParentId` and the shared `DefinitionManifests` table. The other engines each own their initial migration and manifest migration. The local host applies pending migrations on startup. Stop the host and back up the full data directory before upgrading a site you care about. For shared deployments, plan a separate reviewed migration step and rehearse restoration.

Run these commands from the repository root to check the model and inspect the upgrade SQL. The pinned EF tool and the provider's design-time factory run without starting the host. The factory uses an in-memory SQLite database.

```powershell
dotnet tool restore
$provider = "src/Oakhaven.Persistence.Sqlite"
dotnet ef migrations has-pending-model-changes --project $provider --startup-project $provider
dotnet ef migrations script 20261219000000_Initial --project $provider --startup-project $provider
```

For a future schema change, run `dotnet ef migrations add DescriptiveName --project $provider --startup-project $provider` after editing the model. Inspect both directions, the snapshot and the SQL. Test an empty installation and an upgrade with real historical payloads. Each additional provider needs a separate assembly, configuration, design-time factory, migration set and the same behavioral tests.

## Provider configuration and trials

Select one store with `Oakhaven__Provider`. Use `Sqlite` for the original local file. For a server set `ConnectionStrings__Oakhaven` in deployment configuration and supply the target database name. The host applies migrations and seeds an empty store. Changing providers selects a different database. It does not transfer site data. Keep data protection keys in the configured data directory on every provider.

| Provider | EF adapter | Local trial | Recovery rehearsal |
| --- | --- | --- | --- |
| Sqlite | Microsoft 10.0.16 | SQLite 3.54.0 | Stopped host, copied data directory |
| SqlServer | Microsoft 10.0.16 | SQL Server LocalDB 17.0.4025.3 | Native backup with checksum and restore to new files |
| Postgres | Npgsql 10.0.4 | PostgreSQL 14.2 | pg_dump and pg_restore |
| MySql | Oracle 10.0.12 | MySQL 8.0.28 | mysqldump and import |

These are test environments. Use maintained server releases and run the same trials against the deployment versions. The restored databases were opened by the published application. The editor retained the private draft and the visitor endpoint retained the live fixture. No production data was used.

The current routes use lowercase ASCII segments. New paths have a 255-character limit including slashes to match the narrowest provider key. Existing SQLite paths remain readable. Multilingual URLs, accent rules, dynamic route conflicts, collection query performance and cross-engine import are separate future work.

### Repeat the verification

Run `python tests/verify.py` from the repository root on a machine with the .NET SDK, Python 3.10+ and access to three disposable server instances. This runner builds Release with warnings treated as errors, requires the provider trials, and runs the published HTTP smoke test and manifest check. It is suitable for CI. No hosted CI service is configured.

Set the following environment variables through your local secret store or CI runner. Each connection string needs exactly one literal `Database={database}` entry. Supply authentication separately through the connection settings for the test environment. Use isolated instances with permission to create and drop test databases. Each test substitutes a randomly named database and drops it on completion. Never point this runner at a production server.

| Variable | Template example |
| --- | --- |
| `OAKHAVEN_TEST_SQLSERVER` | `Server=(localdb)\MSSQLLocalDB;Integrated Security=True;Database={database}` |
| `OAKHAVEN_TEST_POSTGRES` | `Host=localhost;Username=oak_test;Database={database}` |
| `OAKHAVEN_TEST_MYSQL` | `Server=localhost;User ID=oak_test;Database={database}` |

Ordinary `dotnet test` skips unconfigured server trials. The December 19 checks passed 50 unit tests and 21 integration and architecture tests. The server tests cover migration from baseline, route uniqueness, simultaneous creation and publication, Unicode field values, restart initialization, tree order and published projections. SQLite tests also exercise rollback, legacy JSON and incompatible deployment handling. The recovery rehearsals above were separate manual checks.

## Phase 1 exit

All six foundation items are implemented for the current page workflow. The solution enforces application boundaries, provides four provider migration sets, registers versioned content definitions, supports explicit DI modules, correlates structured operation and error logs, and includes automated unit, integration and HTTP checks.

This is a local development milestone. Shared deployment still requires authentication, policy enforcement, audit, private preview sessions and operational hardening. The design document's later acceptance scenarios for a roster, dynamic profiles and three preview modes remain outside Phase 1.
