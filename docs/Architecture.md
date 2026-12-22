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
| [Oakhaven.TeamPlanner](../src/Oakhaven.TeamPlanner) | Optional member app module: its own persistence context, four provider migration sets, coach pages, API and staff tool | AspNetCore, Persistence.EntityFrameworkCore |
| [Oakhaven.Hosting](../src/Oakhaven.Hosting) | What every site needs around the CMS: staff and member sign-in, invitations, recovery, account mail, maintenance commands, startup and the request pipeline | AspNetCore, Persistence.EntityFrameworkCore |
| [Oakhaven.Web](../src/Oakhaven.Web) | The Portside sample site: local access restrictions, provider choice, content definitions, seed and public Razor partials | Hosting, StarterKit, TeamPlanner and the four provider projects |

**Dependency rules.** The application owns its store interfaces. Only persistence implementations use EF entities, transactions or provider exceptions. Keep authoring and delivery independent. Razor handlers use the application interfaces. The host selects implementations and can supply a different website without changing the application assemblies. [Module boundary tests](../tests/Oakhaven.IntegrationTests/ModuleBoundaryTests.cs) check compiled references. Assembly separation helps prevent accidental coupling. Authorization still belongs on every protected operation.

**Composition.** [Program.cs](../src/Oakhaven.Web/Program.cs) calls `AddOakhavenHosting(data)`, `AddOakhaven(Portside.Register, new RosterModule(), new TeamPlannerModule("players"))` and one configured provider registration. After building the app it calls `InitializeOakhavenAsync`, `UseOakhavenHosting()` and `MapOakhavenModules()` before `MapRazorPages()`. Registration builds a read-only, ordered page catalog once. Duplicate keys including case variants, invalid keys and unsupported inputs fail at registration. Startup checks stored page type keys. Application services, stores and `SiteDb` are scoped. The host supplies the initial page path and site label through `AdminOptions`. The Razor library expects the host to supply `Pages/Shared/_Website.cshtml` for a `SiteView`.

**Future modules.** Add media when their first use cases have defined contracts and tests. Keep staff and member policies separate. A custom app should reference only the contracts it needs and own its business data and migrations. Introduce a worker with the first durable job and an outbox with the first publication side effect that must survive process failure. The current solution contains no placeholder services for these features.

## Invariants and limits

- **Drafts and releases.** `IPageAuthoring` validates the registered fields and publishing prerequisites. Each save or publish appends a revision. A conditional update on the expected draft and the revision insert share a transaction. On a stale write the editor receives HTTP 409. A failed insert rolls back both pointers. Every publish currently advances the draft too. Separate release actions will need independent published-version checks.
- **Public reads.** `IPublishedPages` uses a store that joins only to the published pointer. Navigation and inherited announcements also use that store. `IPagePreview` accepts the working document supplied by the editor. Both paths use the same site template. No query parameter selects a public draft.
- **Stable data.** The original SQLite tables, integer IDs, revision numbers, timestamps, JSON property names and seed content remain compatible. On an empty store, the host supplies ordered seed pages in one transaction. Startup leaves existing pages alone. Stable seed keys for later site migrations remain open.
- **Routing.** Parent and path are fixed on the node. Moving a node would currently alter live structure. A nullable path and unique index support non-routable items. Introduce revisioned hierarchy and a separate route lookup before supporting moves, dynamic pages or redirects. Preserve immutable IDs when migrating.
- **Local operation.** Keep the loopback and Host checks, antiforgery, CSP and cache controls. There is one site with separate staff and member directories. Production audit and recovery remain future work. Never expose the sample through a reverse proxy or tunnel.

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

[Field](../src/Oakhaven.Core/Fields.cs) maps a value type to its editor and validation rules. The built-ins are `text`, `textarea`, `date` (YYYY-MM-DD), `time` (HH:mm), `url` (absolute HTTP or HTTPS), `boolean`, `choice`, `integer` (signed 64-bit), `decimal`, `media` (an asset ID, see [media](#media-library-and-protected-downloads)) and `richtext`. Supply `Hint` for help text. Choices store stable keys. Booleans store `true`, `false` or the empty string for an unset control. Numeric limits use inclusive `Minimum` and `Maximum`. Decimals use a period, up to 28 total digits and an optional fractional digit limit (`Scale`). The editor submits strings and the revision JSON preserves them across providers.

[Rich text](../src/Oakhaven.Core/RichText.cs) is stored as a strict HTML subset: `p`, `h3`, `h4`, `ul`, `ol`, `li`, `strong`, `em`, `br` and `a href`. No other attributes are allowed. A link goes to a page (`page:ID`), an HTTP or HTTPS address or a `mailto:` address. The server rejects any other value rather than cleaning it. Rendering through `Html.CmsRichText` encodes every token again and resolves page links to their current published address. A link to a page that is not published keeps its text. Publishing, moves and Trash check page links in rich text as they do for `link` fields. Search reads only the words.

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

`Nodes.Path` is nullable, with a unique index on it. SQL Server filters out null paths.

Run `dotnet run --project src/Oakhaven.Web --no-build -- --manifest` after a Debug build to emit the versioned JSON catalog without opening the store. Persisted definitions are compared at initialization. Renaming a label and adding an optional field are safe. Removing a type or field, switching its input or routing capability, or newly requiring a field stops startup. A deliberate migration must update the affected payloads and manifest together. On first adoption or a manifest change the initializer also checks stored child relationships, historical field keys and required live values. A failed check rolls back the manifest transaction. Schema migrations run first and remain applied.

Request logs use structured method, endpoint, status and trace fields. The response carries `X-Request-ID`. Unexpected failures return generic problem details with the same identifier, or abort a response already in progress. The application excludes raw exceptions, query strings, form values and SQL from these events. Startup records the selected provider and stage for initialization failures. Staff history is recorded separately from operational logs.

## Page sections and widgets

[Portside](../src/Oakhaven.Web/Portside.cs) registers layout positions, section templates and widgets during startup. Each page can own repeated instances in any registered position. The page body is edited under **Blocks**: an ordered list of widgets that `AllowBlocks` permits for the page type. Body blocks are not inherited. Sections are edited under **Layout**. New sections can propagate down the branch. The older announcement still follows its published ancestors.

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

Each group declares an ASP.NET Core authorization policy. Register it in the host. The settings workspace filters navigation and checks both reads and writes. Missing policies deny access. Portside requires the Staff scheme for its sample policy. Add finer permissions before shared use. Trusted in-process callers of the authoring service are responsible for authorization.

`SettingRevisions` holds settings history on all four providers. Writes apply immediately and append only the selected overrides. An explicit empty value differs from inheriting a default. The group key and revision number form the primary key. Stale saves return HTTP 409. The editor lists the latest 25 revisions. Reviewing a revision merges its overrides with today's defaults. Saving that selection or resetting the group creates a new revision. Startup validates the effective configuration and checks the manifest for incompatible field changes.

Bindings and validators must be deterministic and side-effect free. The optional `changed` callback runs synchronously in the writing process after commit. A failure produces a warning and leaves the saved revision intact. Durable events and distributed notifications remain future work.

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

Collections use the `CollectionRecords`, `RecordVersions` and `RecordRoutes` tables. Records have stable GUIDs and independent draft and published revision pointers. Publishing reserves a collection-scoped slug in the same transaction as the revision write. Historic slugs stay reserved for the same record and redirect to the current published slug. A draft rename leaves public routes untouched. Literal pages resolve first. Directory pages reserve all direct child paths. Removing a collection, rebinding a directory or changing stored field contracts requires migration.

The Database workspace searches by name or URL segment and pages results in groups of 20. Collection definitions are developer-owned. Manager-defined schemas, record reference pickers, saved views, field permissions, record deletion and multilingual routing remain future work. The Database page and its saved draft previews require the Staff policy.

## Optional starter content and widgets

Reference `Oakhaven.StarterKit` from the host and import its namespace. Call any of `cms.AddSharedNotice()`, `cms.AddQuotation()` and `cms.AddFaq()`. Allow the corresponding widget keys `notice`, `quote` and `faq` on the desired sections. The notice and FAQ registrations include non-routable content types. Quotation uses local widget fields. Razor partials ship in the library. Core has no dependency on it. Existing Portside notice and quotation keys are unchanged. As with other definitions, migrate stored usages and the manifest before removing a deployed registration.

## Phase 3 · Staff and member sessions

[Oakhaven.Hosting](../src/Oakhaven.Hosting) uses [explicit cookie schemes](../src/Oakhaven.Hosting/SiteAccess.cs) and separate [typed account directories](../src/Oakhaven.Core/Accounts.cs). `StaffAccounts` and `MemberAccounts` are separate tables on each provider. Each table owns its normalized email index, IDs, ASP.NET Core Identity password hashes, active flags and session stamps. Local console provisioning is trusted and creates active accounts directly. The same email may have independent credentials in each directory.

| Area | Scheme | Scope |
| --- | --- | --- |
| `/admin/login` | Staff | Content, Database, draft previews and staff sign-out, with additional permissions for publishing, Settings and Staff |
| `/members/login` | Member | The private `/members` hub, member sign-out, restricted pages and mounted member apps |
| Public pages | Anonymous, or Member for restricted pages | Published content |

The host binds the built-in Razor pages to explicit policies. Settings also checks its group policy. A new module must protect its own endpoints. Each cookie is HttpOnly and expires after four hours without sliding renewal. The host checks the account ID, active flag and stamp on protected requests. Sign-out clears just the selected session. Login and logout posts use Razor antiforgery validation. Each login page has its own process-wide fixed window of 30 requests per minute. The loopback demo uses HTTP and sets Secure on HTTPS requests only.

The staff cookie is scoped to `/admin`. The member cookie covers the whole site so restricted pages anywhere in the tree can read it. `/admin`, `/members`, `/search` and every module mount are [reserved routes](../src/Oakhaven.Core/Membership.cs). The editor refuses new pages beneath them, and startup fails if an existing page conflicts. Keep the local-only restriction in place.

[Member recovery](../src/Oakhaven.Hosting/Pages/MemberRecovery.cshtml.cs) at `/members/recovery` mirrors staff recovery with its own Data Protection purpose, so staff, verification and member reset links cannot be swapped. It has its own request limit. The link lasts 30 minutes and only active members receive one. Pending and suspended accounts get the same neutral response. A reset checks the current stamp and rotates it in one update, so each link works once and every existing member session ends. The reset writes a `Member password reset` history entry.

### Member groups and page access

Code registers approved groups with `cms.MemberGroup(key, label)`. The group list is part of the definition manifest. Removing a group fails the compatibility check until stored rules and grants are migrated. Grants are stored in `MemberGroupGrants(MemberId, GroupKey, ExpiresAt)`. Public registration never creates a grant. Staff with the `members.manage` permission (Administrators) use **Members** at `/admin/members` to search members, grant or remove groups with optional expiry dates, suspend accounts and reactivate verified ones. The [member directory](../src/Oakhaven.Persistence.EntityFrameworkCore/MemberDirectory.cs) records each change in the staff history.

On every request through the member scheme, the cookie validator checks the active flag and stamp and reloads the unexpired grants into `oakhaven.group` claims. Removing a group therefore denies the next affected request without signing the member out. Suspension rotates the stamp and ends the session. Grants for groups the site no longer registers convey nothing.

Each page revision stores an optional [PageAccess](../src/Oakhaven.Core/Membership.cs) rule. Null adds no restriction. No groups means any signed-in member. Listed groups admit a member holding any of them. The effective `AccessRequirement` combines every published ancestor rule with the page's own, and all of them must pass. Record detail pages use their directory page's requirement. Delivery decides access before answering 404 or issuing a canonical slug redirect. A missing child of a restricted branch uses the deepest existing ancestor's rule, so it reveals nothing. A visitor without a member session is challenged to `/members/login` with a local return URL. A member without the group receives a 403 access-denied page. Navigation links omit destinations the visitor cannot open. That is a convenience, because the destination always enforces the rule. All responses already send `Cache-Control: no-store`.

The editor's **Access** tab shows the inherited audience, the audience after publication and the number of descendants affected. Only member managers can change a rule. Other staff carry the stored rule forward unchanged, and a direct form submission returns 403. Access rules take effect when the revision is published. *Publish layout* keeps the live rule. Publishing an access change writes a `Page access published` history entry. Content-only items cannot carry rules. Sitemaps and protected media do not exist yet. Apply these rules to them when they are built.

### Website search

`/search` uses [ISiteSearch](../src/Oakhaven.Delivery/Search.cs). It reads only published revisions of routed pages and published collection records. It computes each page's audience with the same ancestor rules as page delivery and drops anything the visitor's current groups cannot open before matching, so restricted titles and excerpts never appear. Records inherit their directory page's audience. Groups come from the member cookie validator on each request, so revoking a grant affects the next search. Responses send `Cache-Control: no-store` and `noindex`.

A query needs 2 to 100 characters and at most six terms. Every term must match, ignoring case. Pages match the title, text, textarea and rich text fields, and the same fields in body blocks. Records match by name in the database with `upper()`, which folds only ASCII on SQLite. Title matches rank first. The page scan loads every published routed page on each search. That suits club-sized sites. Replace `ISiteSearch` with an indexed implementation before a site grows to thousands of pages. Hosts style results by overriding `Pages/Shared/_Search.cshtml`.

### Admin search

**Ctrl+K**, **⌘K** or the header's search button opens a dialog on every backoffice screen. The shared [_AdminHeader](../src/Oakhaven.AspNetCore/Pages/Shared/_AdminHeader.cshtml) partial draws the header and the dialog. Its model is the current section's path. [AdminNavigation](../src/Oakhaven.AspNetCore/AdminNavigation.cs) supplies both the header links and the **Go to** results, so they apply the same permissions.

`GET /admin/api/search?q=` requires the `Staff` policy and is mapped by `MapOakhavenModules`. It queries each [IAdminSearchSource](../src/Oakhaven.AspNetCore/AdminSearch.cs) in turn and returns up to five results per group with the group's total. Sources filter by the current staff permissions and scope. Page search covers draft titles, paths and types, not body text. Settings search covers names and hints. Setting values are never searched or returned. The [feature plan](./Admin-Search-Plan.md) lists the sources still to come.

### Team Planner module

[TeamPlannerModule](../src/Oakhaven.TeamPlanner/TeamPlannerModule.cs) is the first mounted member app. It registers the `coaches` group, reserves `/members/planner` and adds a **Team Planner** settings group whose `enabled` switch defaults to on. It also adds a staff admin tool at `/admin/planner` and a member-hub shortcut. The module receives the configured store through [ModuleDatabase](../src/Oakhaven.Persistence.EntityFrameworkCore/ModuleDatabase.cs). It owns `PlannerDb`, with one subclass and migration set per provider and its own `__TeamPlannerMigrations` history table. `ISiteInitializer` migrates registered `IModuleSchema` instances after the CMS schema. Planner tables never appear in the Database workspace.

| Route | Policy | Resource check |
| --- | --- | --- |
| `/members/planner` | `club.planner.coach`: Member scheme with the `coaches` group | Lists only teams the member coaches. Scheduling checks the team assignment. |
| `/members/planner/practices/{id}` | Same | `club.planner.view-practice` admits only a coach of the practice's team. Other teams' practices return 404. Marks accept squad players on the published roster only. |
| `/members/planner/api/practices/{id}` | Same, via a route group | Same check. Missing sessions get 401, not a redirect. |
| `/admin/planner` | `club.planner.staff`: Staff scheme with `members.manage` | Creates teams, assigns active Coaches members and published players, and shows aggregate in and out counts only. |

When the setting is off, every planner page and API returns 404 after its policy runs. The hub hides the shortcut and the data stays intact. Turning it on again restores attendance. The planner reads only the name of published roster records through `IPublishedRecords`. Coaches need no CMS account. Attendance rows record the changing member ID and time. Attendance changes are app data and never pass through page publishing.

### Staff invitations and permissions

The single site uses three [staff roles](../README.md#invite-and-manage-staff). The console can create the initial administrator only when no staff account is active. The [staff directory](../src/Oakhaven.Persistence.EntityFrameworkCore/StaffDirectory.cs) checks the acting administrator and protects the last active administrator in a serializable transaction. Role and status changes rotate the account stamp. The staff cookie validator reads the role from the current account on every protected request and derives permission claims.

Only staff administrators can issue or revoke invitations. Each normalized email has one invitation row. A replacement changes its random ID. [StaffInvitations](../src/Oakhaven.Hosting/StaffInvitations.cs) protects the ID with a dedicated Data Protection purpose for 24 hours. The issuing administrator must still be active with the same stamp. Opening the link reads the pending invitation. The antiforgery-protected POST conditionally consumes it and creates the staff account in one transaction using the saved email and role. Staff invitation and access changes emit structured events with IDs, excluding passwords and protected links. The staff history table also records these changes.

### Content branches and collections

Staff accounts and invitations have a nullable `ScopeJson` column. Null preserves whole-site access. A restricted [StaffScope](../src/Oakhaven.Core/Staff.cs) lists branch root IDs and collection keys independently. The administrator form validates selections against the current tree and collection catalog. Acceptance copies the stored invitation scope. Changing scope rotates the session stamp even if the role stays the same.

The staff cookie validator derives scope claims from the account on each protected request. [StaffPermissions](../src/Oakhaven.AspNetCore/StaffPermissions.cs) walks parent IDs from assigned roots, including non-routable content and future children. The editor filters its tree and checks the requested node or creation parent before loading or changing a draft. Database checks the collection before listing, searching, editing, previewing or publishing records. Cross-workspace previews require access to both the collection and directory branch. Published references and inherited layout remain available for rendering. These authoring rules do not define a website audience.

### Staff MFA, recovery and audit

Staff accounts alone carry protected factor data and an optimistic concurrency version, and the site keeps a `StaffHistory` table. Existing accounts begin unenrolled. [Staff login](../src/Oakhaven.Hosting/Pages/StaffLogin.cshtml.cs) issues a five-minute protected challenge after password verification. Only successful verification creates a staff cookie with the MFA claim. With the local testing switch `-OptionalStaffMfa`, the host also accepts password-only sign-ins. Those cookies carry a password claim and a random identifier specific to that host run. Validation still checks the account, stamp and current permissions. The default configuration rejects password-only cookies. First sign-in requires setup. Otp.NET verifies six-digit time-based codes with one adjacent 30-second step on either side. The last accepted step prevents replay. A conditional write checks the active account, session stamp and factor version before changing the protected factor state.

[Staff tokens](../src/Oakhaven.Hosting/StaffTokens.cs) separate the login challenge, recovery link and account-bound authenticator data by Data Protection purpose. Ten random 96-bit backup codes are displayed once. Only hashes are stored inside the protected state. A backup code can authorize a new enrollment challenge. Completing replacement rotates the session stamp and replaces the entire factor state. Password resets check the active account stamp and rotate it atomically while retaining MFA. The staff login and recovery endpoints use separate process-wide request limits. Protect the keys and pickup files with host access controls.

[Staff security](../src/Oakhaven.Persistence.EntityFrameworkCore/StaffSecurity.cs) writes timestamped events with an actor ID when known, action and target. The current site database defines the site boundary. The editor obtains the staff actor from validated cookie claims. Content, layout, collection and settings writes include history in the same transaction. Only staff administrators can browse `/admin/audit`. The application exposes no history editing or deletion. Database operators can change this table. Independent tamper protection, retention and operator-assisted recovery remain future work.

### Member verification

`MemberAccounts` alone has a nullable request timestamp. The [enrollment store](../src/Oakhaven.Persistence.EntityFrameworkCore/MemberEnrollment.cs) treats inactive rows with a timestamp as pending and those without one as suspended. Existing accounts keep their status. The initial request accepts only an email address. Duplicate, suspended and already active addresses receive the same browser response. Requests within a minute do not issue another link.

[MemberVerification](../src/Oakhaven.Hosting/MemberVerification.cs) protects the pending ID and stamp with a member-specific ASP.NET Core Data Protection purpose and a one-hour lifetime. Reissuing a link rotates the stamp. A GET displays the password form without consuming the request. An antiforgery-protected POST validates the password, then a single conditional update installs its Identity hash, activates the member and invalidates the stamp. No staff or group grant is created. The member signs in separately. Registration and verification share a process-wide rate limit of 30 requests per minute.

The local delivery adapter writes one text file per message under the data directory's `mail` folder. An operator with file access can redeem a link. Keep the folder private. To opt into SMTP, set `Oakhaven__Smtp__Host`, `Oakhaven__Smtp__From` and optionally `Oakhaven__Smtp__Port` (default 587), `Oakhaven__Smtp__Username` and `Oakhaven__Smtp__Password` through deployment configuration. The SMTP adapter requires STARTTLS. Delivery failures log the exception type and require a new request. By default links point to the configured loopback port, so they only open on the host machine. Set `Oakhaven__PublicUrl` to the site's HTTPS origin, such as `https://www.example.com`, to send links that work elsewhere. [AccountLinks](../src/Oakhaven.Hosting/AccountLinks.cs) never uses the request's Host header, and startup fails if the address has a path or uses plain HTTP away from this machine. Replace `IAccountMail` for another delivery mechanism. Never include live verification URLs in logs or support tickets.

## Phase 4 · Trash and the sitemap

`Nodes` has nullable `TrashedAt` and `TrashRoot` columns, with an index on `TrashRoot`. [SiteDb](../src/Oakhaven.Persistence.EntityFrameworkCore/SiteDb.cs) gives `Node` a global query filter, so every read path skips Trash unless code opts out with `IgnoreQueryFilters`. Public routes, navigation, shared content, search, the sitemap, the editor tree, previews and writes all see a trashed node as missing. Its revisions are never deleted. `IgnoreQueryFilters` turns off filters for the whole query, so a query that opts out must check `TrashedAt` itself for any side that should stay live.

**Move to Trash** needs the publish permission and scope over the page. It checks the expected draft version, so a stale editor gets 409. It refuses the home page. It also refuses while anything outside the branch would lose a live reference: published pages and content items (fields and layout widgets), effective settings, or published collection records. The check reuses the field validators with the branch marked unavailable and reports only references the move would break. Draft-only references do not block, because publishing them fails later with the normal reference error. One transaction marks the node and every live descendant with the same `TrashRoot`, then re-checks for children created concurrently.

A trashed node keeps its path, so the unique index still reserves it. Creating a page at that address reports that the URL is in use. **Trash** at `/admin/trash` lists branches the user could edit before the move. **Restore** needs the publish permission. It refuses when the parent is still in Trash, or when an app installed since the move has reserved one of the paths. It restores the branch exactly, including publication state and access rules, so published pages go live again immediately. Startup validates trashed revisions with the others, so a restore never brings back content the current definitions reject. Moves and restores write `Moved to Trash` and `Restored from Trash` history entries.

**Delete forever** needs the `content.purge` permission, which only administrators hold. The administrator types the branch title back to confirm, so a stray click or a replayed form cannot delete. One transaction removes the branch's redirects, revisions and nodes, leaves first, because MySQL checks the self-referencing key row by row. It also removes the deleted IDs from staff scopes. It refuses, naming the accounts, while a staff member's scope covers nothing but the branch. An empty scope is invalid and a null one means the whole site, so the administrator reassigns them first. A pending invitation that would grant nothing is revoked. Node IDs are never reused: SQLite's `Nodes` key uses `AUTOINCREMENT` and the server engines use identity columns. A draft link or old grant that names a deleted ID therefore stays dead. Publishing such a draft fails with the normal reference error. Deletion writes a `Deleted from Trash` history entry. A backup is the only way back.

### Page moves and redirects

The editor's **Location** group moves a node under another parent, optionally with a new URL segment. It needs the publish permission and scope over both locations. [PageAuthoring](../src/Oakhaven.Authoring/PageAuthoring.cs) refuses the home page, a stale version, a parent inside the node's own branch, a parent whose type does not allow the child, a routed page under a content item, and a published page under an unpublished parent. One transaction then re-parents the node and rewrites the paths of the whole branch, including descendants in Trash, so a later restore lands at the new address. The move fails if any new path is taken, reserved or longer than 255 characters. Moving does not change draft versions or revisions.

Redirects are stored in `PageRedirects(Path, NodeId, CreatedAt)`. A move records the branch root's old path against the node ID and removes redirects that the branch now occupies, because a live page always wins. Delivery checks redirects only after no page or record matches. It takes the longest redirected prefix, so descendants and record detail pages follow their directory, and resolves against the node's current path, so later moves chain. It answers 301 only when the target resolves to a published page, after at most five hops. The public route applies the target's audience before redirecting, so an old address reveals no more than the new one. Internal links store page IDs and need no rewrite. Redirects to a trashed or unpublished node answer 404.

Before a routed page changes parent, the editor compares the branch audience before and after. If it differs, the move stops with both descriptions and asks for **Confirm audience change**. Moves write a `Page moved` history entry with both paths.

**Redirects** at `/admin/redirects` lists every redirect with its destination, or notes that the page is in Trash. Only publishers with whole-site scope manage redirects, because a redirect answers for any address. [RedirectAuthoring](../src/Oakhaven.Authoring/Redirects.cs) adds an address from an old site or a printed flyer. It lowercases the address, trims trailing slashes and requires lowercase segments of letters, digits and hyphens, up to 255 characters. It refuses reserved routes, the path of any page including one in Trash, and existing redirects. The destination must be a published routed page. The store re-checks inside its transaction and treats a unique-key race as taken. Manual redirects behave like move redirects: they cover the addresses beneath them and follow the page when it moves. Removing one makes the address answer 404 unless a page uses it. Additions and removals write `Redirect added` and `Redirect removed` history entries. Bulk moves are not built yet.

`/sitemap.xml` lists published routed pages whose audience is public, plus the published records beneath public directory pages, up to the protocol's 50,000 URLs. It uses the same audience resolver as search, so the two cannot disagree. URLs use the request origin, which the host check already limits. `/robots.txt` disallows `/admin`, `/members` and `/search` and names the sitemap.

### Media library and protected downloads

`MediaAssets` holds one metadata row per file: ID, safe file name, sniffed content type, length, SHA-256, alternative text, optional audience, published flag, creation time and a version for concurrency. Binaries go through [IMediaFiles](../src/Oakhaven.Core/Media.cs). The host stores them as `media/{id}` under the private data directory, written to a temporary name and renamed, so nothing is ever served by static-file middleware.

The [media browser](../src/Oakhaven.AspNetCore/Pages/MediaLibrary.cshtml) searches the full library before paging in groups of 50. List, Grid and Large share the same filters and stable sorting. The inspector edits optional title and description separately from alt text. Administrators can request usage details for the selected asset. The page editor opens the same browser in image-only picker mode in a modal. It loads the saved selection directly by asset ID, independent of the current page or filters. Choosing a new image requires JavaScript. The picker checks the sending window and origin before updating the draft field.

`MediaFolders` stores the hierarchy. Each asset has one nullable folder reference. Folder changes leave the binary and public URL alone. Sibling names are normalized and unique, cycles are rejected, and only empty folders can be deleted. `MediaTags` and `MediaAssetTags` hold reusable names and membership. Autocomplete suggests tags in use. The library applies folder scope, optional descendants, and Any, All or Untagged matching before sorting and pagination. The backup includes folders, tags and links.

Uploads retain the original basename for staff search. [PhotoFields](../src/Oakhaven.AspNetCore/PhotoFields.cs) reads camera make, model and original capture time with optional offset using MetadataExtractor. Missing or malformed fields stay unknown. Capture filters use the camera's calendar day, upload filters use UTC. Normalized search columns are maintained on insert and update. The public image helper and file responses do not add these staff fields. An original download can still contain embedded metadata, including location.

Uploads at `/admin/media` accept JPEG, PNG, GIF, WebP and PDF up to 10 MB. The type comes from the file's leading bytes, never from the client's name or header, and the stored name is rebuilt from safe characters with the matching extension. SVG and HTML are refused because browsers run script in them. New uploads are drafts with the public audience. Staff with the publish permission publish, unpublish and move files to Media Trash. Member managers choose the audience with the same choices as page access. Choosing several files uploads them two at a time, with a per-file result, cancel and retry. Changes are audited as `Media uploaded`, `Media updated`, `Media moved to Trash`, `Media restored as draft` and `Media permanently deleted`.

**Media Trash** keeps the original, ID, metadata, tags, audience and folder, and clears cached copies when the file moves to Trash. Previewing a trashed file can cache resized copies again; deleting forever removes them. Trashed files are excluded from lists, pickers, publishing checks and public delivery; publishers preview them at `/admin/media/{id}/file?trash=true`. Restore returns a file as a draft, to Unfiled if its folder was deleted meanwhile. Deleting forever needs the administrator purge permission, the typed file name and a fresh usage check. The row goes first, then the original and copies; IDs whose storage cleanup failed stay in `MediaCleanup` for **Retry storage cleanup**. Backups include trashed originals but not pending cleanup rows. Batch edit, move, Trash and restore send one ID and version per request, so each file succeeds or fails on its own; a selection persists across pages of the same filters for the session.

**Convert to WebP** creates a separate draft from a still JPEG, PNG or GIF. The source, its URL and every page using it stay unchanged. [WebPEncoder](../src/Oakhaven.AspNetCore/WebPEncoder.cs) calls libwebp 1.6.0 directly, with Paint.NET's WebP plug-in settings (Photo preset, method 6). [MediaImages.DecodeUpright](../src/Oakhaven.AspNetCore/MediaImages.cs) decodes at full size into sRGB and applies camera orientation by moving whole pixels. The output carries no EXIF, XMP or ICC chunk. Defaults are Photo at quality 90 for JPEG and Lossless for PNG and GIF; [WebP-Benchmark.md](./WebP-Benchmark.md) has the measurements. **Compare** encodes once and keeps the result in a per-user memory cache for ten minutes, and **Create** reuses it when the source version and settings still match. [WebPConversions](../src/Oakhaven.AspNetCore/WebPConversions.cs) runs one full-size encode at a time and lets each staff account have at most two waiting or running. An aborted request stops libwebp at its next progress report. Lossless is limited to 25 megapixels, and output over 10 MB is refused. Imports use the cdecl convention that libwebp exports, which matters on win-x86. `AddConversion` rechecks the source version inside a serializable transaction, then copies folder, tags, title, description, alt text, audience and photo fields. It records `SourceId` (without a foreign key) and the encoder settings in `Conversion`. A repeat for the same source and settings returns the earlier draft, including when two conversions race, so retrying a batch never duplicates successes. WebP, PDF and animated files are skipped with a reason. Conversions are audited as `Media converted to WebP`. The **Converted copies** filter lists them. Drafts are ordinary originals, so clearing the cache leaves them and backups include them.

`/media/{id}/{name}` answers 404 for unknown and draft assets alike, then applies the asset's audience exactly like a page: a sign-in challenge or 403. It streams with range support, `X-Content-Type-Options: nosniff` and a sandboxed CSP, and PDFs download as attachments. The global `no-store` header stays, so no shared cache keeps a private file. Staff preview drafts through `/admin/media/{id}/file`, which the staff cookie and policy protect. `/media` is a reserved route.

The `media` field input stores an asset ID. Saving a draft only checks the format. Publishing a page, layout, content item or record, or saving settings, requires each chosen asset to be published, including inside repeater rows; a file in Media Trash gets its own message. While a published page, content item, record or current settings revision mentions an asset's ID, the library refuses to unpublish or delete it and shows the references to administrators. The check is a text match on stored JSON, which is exact because IDs are random GUIDs. `Html.CmsImageAsync(value)` renders an image only when the asset is published, an image, and allowed for the visitor. An asset's audience is independent of the pages using it, so give a members-only page members-only images. Settings and Database forms show a media field as a plain ID box. Focal points and replacement are not built yet.

### Image sizes

Uploads of images are decoded by [SkiaSharp](https://github.com/mono/SkiaSharp), which is MIT-licensed and ships native libraries for Windows, macOS and Linux. [MediaImages.Inspect](../src/Oakhaven.AspNetCore/MediaImages.cs) reads the size without decoding pixels, applies the camera's EXIF orientation and refuses files it cannot read or that declare more than 50 megapixels, since a 10 MB file can still decompress to gigabytes. It also counts frames, so an animated GIF or WebP is told apart from a still one. The displayed width and height and an `Animated` flag are stored with the asset.

**Focus point and named crops.** A still image of known size can carry one focus point, stored as `FocusX` and `FocusY` in hundredths of a percent of its displayed (oriented) width and height. Saving it is a new asset version and an audited change, and WebP conversions copy it. Templates opt into a shape registered with `cms.ImageCrop("card", "Player card", 1, 1)` and call `Html.CmsImageAsync(value, sizes: "...", crop: "card")`, linking `Html.CmsCropStyles()` in the head; an unregistered name throws. The browser does the cropping: the image keeps its proportional copies and `srcset`, and `object-fit: cover` shows the largest rectangle of the crop's shape. [FocusCrop](../src/Oakhaven.Core/ImageCrops.cs) centers that rectangle on the focus and clamps it to the edges, then converts it to the `object-position` that shows exactly that rectangle. The site's Content-Security-Policy refuses inline style attributes, so [MediaCrops](../src/Oakhaven.AspNetCore/MediaCrops.cs) serves `/media/crops.css`: one `aspect-ratio` rule per registered crop, and classes for whole percents, tenths and hundredths of position on each axis, which compose through CSS custom properties into a position accurate to a hundredth of a percent. The stylesheet is generated from the registry, versioned by hash and cached as immutable. The `width` and `height` attributes keep the original's proportions, so a template that forgets the stylesheet shows the whole image rather than a stretched one; the crop's `aspect-ratio` rule overrides them. `sizes` is scaled by how much wider than the box the image is drawn, so the browser still picks a sharp copy. Moving the focus changes only markup: originals, cached copies and URLs stay the same, so there is no crop cache to invalidate and no render to race. The trade-off is bytes: the browser downloads the whole image, including the part the crop hides. Animated images and images of unknown size have no focus point and fill a crop from the center. Any staff member may set the focus, as with alt text; on a published file the change is live at once, which the panel says. The inspector's **Focus point** panel sets the point by click, tap, drag, arrow keys (Shift for larger steps) or typed percentages, and previews every registered crop live with the same geometry.

`MediaAsset.Renditions` offers still JPEG, PNG, GIF and WebP images at 320, 640, 1280 and 2048 pixels wide, only below the original width. Animated GIF and WebP files are always served as uploaded, since a copy would keep only the first frame, and `MediaImages.Render` refuses them. `/media/{id}/{name}?w=500` and the staff preview accept any `w` or `h`. They check the asset and audience exactly as for the original, then serve the nearest copy up as WebP, without a redirect: a height is turned into a width by the image's proportions, the larger wins when both are given, and a request wider than every copy gets the original. A sized response carries `Content-Location` naming what was sent, such as `?w=640` or the plain address for the original. Snapping to the four widths keeps the cache from filling with variants. Files without copies, such as animated images and PDF, ignore the size. [MediaRenditions](../src/Oakhaven.AspNetCore/MediaImages.cs) makes a copy on first request, at most four at a time, and keeps it as `renditions/{id}-{width}.webp` under the data directory. Re-encoding drops embedded metadata such as the camera's GPS position, which the original keeps. Deleting an asset removes its copies. The folder is a cache: backups leave it out and a restored site makes the copies again. The inspector's **Cached copies** panel lists each width the file can be served at with its height, whether it is cached and its size on disk, read from file metadata alone so inspecting never renders. Any staff member can clear one width or all copies of a file; the original, its details and its URLs are untouched, and the next request makes the copy again. Clearing bumps a generation for each cleared width, so a request that arrived before the clear, even one still waiting for a render slot, answers with its render but does not write the copy back. The guard is per process; two instances sharing a data folder could restore each other's cleared copies. **Clear all** also removes copies left at widths the file is no longer offered at.

`Html.CmsImageAsync(value, cssClass, sizes)` writes `width` and `height`, so the page doesn't jump while images load. When copies exist it also writes `srcset` and `sizes`, which default to `100vw`, and sets `src` to the 1280-pixel copy or the largest smaller one. The original is offered only when no copy is as wide, so a large photograph is never sent to a phone.

### Backup and restore

`dotnet Oakhaven.Web.dll --backup site.zip` checks and migrates the site like a normal start, then writes one archive. [SiteBackup](../src/Oakhaven.Persistence.EntityFrameworkCore/SiteBackup.cs) reads every table of the CMS context and of each module that exposes `IModuleSchema.Data`, through the EF model rather than provider SQL. Each table becomes `site/{Table}.json` or `modules/{module}/{Table}.json`, ordered by key with trees written parents first. Media binaries go in `media/{id}`, and the host adds the Data Protection key ring as `keys/*.xml`. `backup.json` records the format, time, provider, row counts and applied migrations by name. The archive holds password hashes, authenticator secrets and the keys that unlock them. Store it like a secret. The command refuses to overwrite an existing file.

`--restore site.zip` needs a database with no Oakhaven rows, which in practice means a new database or SQLite file. It creates the empty schema and compares the backup's latest migration with this release's by name, refusing a mismatch. While Oakhaven is in alpha every release names its single migration `Initial`, so this check cannot tell alpha builds apart, and a backup restores only into the build that made it. All rows load in one transaction per context with their original IDs. SQL Server uses `IDENTITY_INSERT`, and PostgreSQL moves its identity sequences past the restored rows. The stored definition manifest is checked before commit. The normal startup checks run before the media files and keys are copied. Restored keys never replace a key file that already exists. The keys work from any folder or server, because the Data Protection application name is fixed rather than taken from the content root path. DateTime values are stored as UTC on every provider.

Because rows pass through the model, a backup from one provider restores into another. The provider trials restore each server's backup into a second database on that server and into SQLite, then compare every row. Identity columns and audit history continue from the highest restored ID. Tables load whole into memory, which is fine for club-sized sites. Larger installations should use the native tools in the table below.

## Migrations and verification

Oakhaven is in alpha, so there is no upgrade path. Each provider project has one `Initial` migration generated from the current model. For a schema change, edit the model, delete the provider's `Migrations` folder and regenerate it, for each of the four providers:

```powershell
dotnet tool restore
$provider = "src/Oakhaven.Persistence.Sqlite"
Remove-Item -Recurse "$provider/Migrations"
dotnet ef migrations add Initial --project $provider --startup-project $provider
dotnet ef migrations has-pending-model-changes --project $provider --startup-project $provider
```

The design-time factory runs without starting the host and uses an in-memory SQLite database. Inspect the generated SQL with `dotnet ef migrations script`. Existing databases are not upgraded: delete the data directory, or use a new server database, after a schema change. Modules such as the Team Planner keep their own migration history. Each additional provider needs a separate assembly, configuration, design-time factory, migration and the same behavioral tests. Before the first release, replace this with additive migrations and an upgrade rehearsal.

## Provider configuration and trials

Select one store with `Oakhaven__Provider`. Use `Sqlite` for the original local file. For a server set `ConnectionStrings__Oakhaven` in deployment configuration and supply the target database name. The host applies migrations and seeds an empty store. Changing providers selects a different database. Use `--backup` and `--restore` to move a site between providers. Keep data protection keys in the configured data directory on every provider.

| Provider | EF adapter | Local trial | Recovery rehearsal |
| --- | --- | --- | --- |
| Sqlite | Microsoft 10.0.16 | SQLite 3.54.0 | Stopped host, copied data directory |
| SqlServer | Microsoft 10.0.16 | SQL Server LocalDB 17.0.4025.3 | Native backup with checksum and restore to new files |
| Postgres | Npgsql 10.0.4 | PostgreSQL 14.2 | pg_dump and pg_restore |
| MySql | Oracle 10.0.12 | MySQL 8.0.28 | mysqldump and import |

These are test environments. Use maintained server releases and run the same trials against the deployment versions. The restored databases were opened by the published application. The editor retained the private draft and the visitor endpoint retained the live fixture. No production data was used.

The current routes use lowercase ASCII segments. New paths have a 255-character limit including slashes to match the narrowest provider key. Existing SQLite paths remain readable. Multilingual URLs, accent rules, dynamic route conflicts, collection query performance and cross-engine import are separate future work.

### Repeat the verification

Run `python tests/verify.py` from the repository root on a machine with the .NET SDK, Python 3.10+ and access to three disposable server instances. This runner builds Release with warnings treated as errors and requires the provider trials. It runs the published HTTP smoke test with the manifest check and a backup restored into a fresh data directory. [The Providers workflow](../.github/workflows/providers.yml) runs it on GitHub Actions with SQL Server 2022, PostgreSQL 16 and MySQL 8.0 service containers. The repository has no remote yet, so the workflow has not run on a hosted runner.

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
