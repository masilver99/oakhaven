# Oakhaven · A code-first CMS for ASP.NET Core

**Design proposal · December 2026**<br>
Jump to [inherited layouts](#inherited-page-layouts), [content items and menus](#content-items-and-menus), [website search and sidebars](#website-search-and-sidebars), [field types](#field-types-and-reusable-editors) or [editing from preview](#editing-from-preview). [Membership, private areas and custom apps](#6-registration-private-areas-and-custom-apps) are covered in section 6. The accompanying [interactive prototype](./cms-prototype.html) uses a fictional soccer club. Open it locally in a browser. Reload to reset the sample data.

## 1. Start with the editor's decision

**Do I want to change one player, every profile, or the roster?** Those three actions deserve three clearly labeled destinations.

| Intent | Where to work | What goes live |
|---|---|---|
| Correct Nia's goal total | Database → Players → Nia Brooks | Publish player updates Nia wherever the site reads her record. |
| Change the biography heading on every profile | Content → Players → Player profile → Blocks → Biography | Publish page updates the shared presentation. All player drafts stay private. |
| Show only midfielders on a page | Content → Players → Blocks → Player list | Publish page updates the list query. Individual profiles remain accessible. |
| Add a submenu link | Content → Main navigation → Club | Publish menu updates every placement of this menu. |
| Add a contact line to the site footer | Content → Home → Layout → Club footer | Publish layout updates pages that inherit this section. |
| Add a section above the biography | Developer project → Player profile definition and Razor view | Deploy the compatible definition and view. A required change needs a migration for existing pages. |
| Collect a preferred foot | Database → Players → Manage fields | A manager adds an optional field. A publisher decides which public block, if any, displays it. |

A content definition sets the rules for a type of item. A page is a content item with a website route. Menus and menu items also belong in the content tree and have no route of their own. A database record represents a thing the site knows about. A single **Player profile** node serves any number of player URLs. A record can appear in multiple places, and some records never need a URL.

```text
Content                                       Database
Home                                          Players
├─ Our club                                     Maya Ortiz   /players/maya-ortiz
├─ Players              /players                Nia Brooks   /players/nia-brooks
│  └─ Player profile    /players/{slug}         Sofia Ellis  draft only
├─ Fixtures                                   Season statistics
├─ News                                         Player → Season → Totals
└─ Visit us
```

**Try it in the prototype.** Choose Nia Brooks. Her draft has six goals and her published record has five. Under Blocks, change the Biography heading to “Meet the player.” Compare Draft, Page only and Published in Preview. The middle view shows the new heading with five goals. Switch to Sofia Ellis to see the draft-only case. Then open the Players parent page and filter its Player list by position.

## 2. What to borrow and where to simplify

This review uses product documentation, including versioned examples. The middle column records documented features. The last column gives design judgments for this product. It does not score vendors or assume that a missing example means a capability is unavailable.

| Reference | Useful pattern | Friction to design out |
|---|---|---|
| **Umbraco CMS** | The [v13 backoffice](https://docs.umbraco.com/umbraco-cms/13.latest/fundamentals/backoffice/sections) combines section navigation with a content tree. [Document Types](https://docs.umbraco.com/umbraco-cms/13.latest/fundamentals/data/defining-content) supply icons and parent rules. [Block Grid](https://docs.umbraco.com/umbraco-cms/13.latest/fundamentals/backoffice/property-editors/built-in-umbraco-property-editors/block-editor/block-grid-editor) supports nested areas and block restrictions. | Keep the tree, icons, rules and context-sensitive picker. Grid spans and nested layout decisions add work for writers on a fixed-design site. Put that geometry in Razor and CSS. |
| **Umbraco UI Builder** | This separate product supplies [collection lists](https://docs.umbraco.com/umbraco-ui-builder/collections/list-views) and [tabbed record forms](https://docs.umbraco.com/umbraco-ui-builder/collections/editors) through developer configuration. | Make lists, forms and preview targets part of the core product. Adding an optional collection field should not require building another admin screen. |
| **Optimizely CMS 13** | [Property attributes](https://docs.optimizely.com/cms-13/docs/property-attributes) constrain content areas in C#. Its [refactoring guide](https://docs.optimizely.com/cms-13/docs/refactor-content-type-classes) describes how a rename without a stable GUID can create a second type. | Require stable identifiers for types, sections, fields and blocks. Fail a deployment check if a rename would orphan content. Make the allowed set explicit for every section. |
| **Xperience by Kentico** | [Sections and widget zones](https://docs.kentico.com/documentation/developers-and-admins/development/builders/page-builder/sections-for-page-builder) separate markup from widgets. [Content modeling guidance](https://docs.kentico.com/guides/architecture/content-modeling/content-modeling-guide/store-content) distinguishes reusable data from webpages. | Combining restrictions at several levels can make a missing widget hard to explain. Show editors a single list of valid choices. Give developers a diagnostic view of the effective rules. Give every displayed field an identifiable owner. |
| **Wix CMS** | [Dynamic pages](https://support.wix.com/en/article/cms-about-dynamic-pages) give collection items individual URLs, and [preview](https://support.wix.com/en/article/cms-previewing-dynamic-pages) lets an editor switch and edit items. | Borrow this interaction directly. Keep record selection separate from page configuration. Add a preview of the exact scope of a page-only publish. |
| **Drupal Views** and **Payload** | [Views](https://www.drupal.org/docs/8/core/modules/views/overview) builds query-driven displays. [Payload presets](https://payloadcms.com/docs/query-presets/overview) preserve list filters, columns and sorting. | Keep a user's private admin view separate from a public query. Changing a grid filter must never silently change the website. |
| **Sanity** | [Presentation resolvers](https://www.sanity.io/docs/visual-editing/presentation-resolver-api) map routes to documents and documents to locations. | Make discovery bidirectional. From a record, show its profile, known references and relevant lists. From a page, take the editor to the record that owns a value. |
| **Orchard Core** | Its [YesSql model](https://docs.orchardcore.net/en/latest/topics/data/yessql/) stores documents and builds relational indexes. [Data migrations](https://docs.orchardcore.net/en/stable/reference/modules/Migrations/) evolve definitions. [All four requested engines](https://docs.orchardcore.net/en/stable/) are supported. | A JSON payload alone makes filterable fields expensive. Index fields intentionally. Use Orchard Core as the technical benchmark before committing to maintain a custom persistence layer. |

**Build decision.** The distinctive feature is the connection between the content tree, record editor and publish preview. Prototype that workflow first. For a faster product experiment, compare an Orchard Core module with a small independent ASP.NET Core host using the same player scenario. Prefer the independent host if enforcing one source of layout definitions and independent page/record releases requires replacing Orchard's normal editing pipeline. Avoid building a plugin marketplace or a general drag-and-drop designer during this evaluation.

## 3. Admin experience

Use a persistent top menu with **Content · Database · Media · People · Settings**. Show the active site, environment and signed-in user. Filter navigation by permission and enforce the same permissions server-side. Keep each workspace's selection, search and scroll position when switching. Provide a global search with results grouped by page, record and asset.

### Content items and menus

**Use “content item” for an entry in the tree.** A content type defines the fields, permitted children, editing experience and publishing rules. A page is a content item that owns a route. A private page still owns a route and checks access when someone requests it. A published menu can appear on a thousand pages without ever owning a URL. Publication makes its data available to the website.

| Content type | Own URL | What the editor manages |
|---|---|---|
| Page | One per site and language | Page properties, blocks, layout and access |
| Dynamic page | A route pattern such as `/players/{slug}` | Shared presentation and the selected collection |
| App entry | A route prefix such as `/members/planner` | Module placement and access |
| Menu | None | Name, parent and an ordered tree of menu items |
| Menu item | None | Link label, destination, position and child items |
| Folder, if a project defines one | None | Organization and allowed children |

Call the workspace **Content**, the left panel **Content tree** and the creation action **Add content**. Use specific labels like **Publish page**, **Publish menu** and **Edit menu item** where the type is known. “Node” is useful in code for a position in the tree. Keep database records in their collections unless a developer explicitly defines a tree representation.

#### Menu structure and placement

A developer registers Menu and Menu item like any other content types. The allowed child types on each definition control where an editor can add them. A project can allow a Menu under Home, a section page, a private area or a folder of its own design. The CMS needs no special directory or naming convention.

```text
Home                                   /
├─ Our club                            /club
│  └─ Footer links                     Menu
│     ├─ About us                      → Our club
│     └─ Directions                    → Visit us
├─ Visit us                            /visit
└─ Main navigation                     Menu
   ├─ Club                             Group without a link
   │  ├─ Our club                      → Our club
   │  └─ Visit us                      → Visit us
   └─ Players                          → Players
      └─ Maya Ortiz                    → Player profile + Maya’s record
```

Three decisions stay independent.

1. **Where is the menu managed?** The menu's parent determines its place in the tree and inherited access. In this design a menu under Member hub is available only to eligible members, even if a public page references it. Moving it to a less restricted parent needs an access impact check.
2. **What does the menu contain?** Each menu item links to a page, an app entry, a dynamic page plus a record, or acts as a grouping label. Store stable references. Resolve current published URLs at delivery. The menu label can differ from the page title. Reordering links leaves routes untouched. A link can have children and a separate submenu toggle.
3. **Where does it appear?** Put a Menu block in an allowed section and select a menu by ID. The same menu can render as a header dropdown, expanded sidebar list or footer columns. A developer can add another renderer without copying menu items.

**Try it.** Select **Content → Main navigation** and use the plus beside **Club** to add a child. Choose **Visit us** as the destination and call it “Stadium tours”. Compare **Draft** with **Published**, then try the Dropdown, List and Inline previews. Publish the menu. Both “Stadium tours” and the footer's “Directions” reach `/visit`. To start from scratch, use **Add content → Menu**, choose **News** as its parent and publish the menu after adding items.

**Publication and access.** Save the ordered menu tree as one revision so a parent and its children go live together. List affected placements before publishing. Reject cycles and cross-menu parents. Show an editor which links are unavailable. For visitors, prune inaccessible branches, unpublished targets, disabled apps and empty groups before rendering HTML. Enforce access again on the destination. Exclude non-routable items from route generation, canonical URLs, sitemaps and standalone website search results. Keep them discoverable in staff search.

### Inherited page layouts

**A header or footer is a use for a section.** Register section types once in code and make them available to every page. A developer supplies the Razor view, CSS, allowed blocks and sensible defaults. Editors choose how many instances to add, where to put them and whether to pass them down the content tree. A page can have two navigation bars or none. A Menu is still a content item. Any compatible section can display a Menu block pointing to it.

**Try it.** Open **Content → Players → Layout → Add section**. Choose **Announcement**, call it “Weekend update” and keep **This page and descendants**. Move it above the club header. Open **Player profile → Layout** to see **From Players**. The announcement appears in Draft. Compare **Page only** to see the profile without the unpublished parent change. Return to Players and choose **Publish layout**. The confirmation lists Player profile. News and Visit us keep their current layouts.

**Try a new branch.** Select Our club, then **Add content → Page**. The demo lists published parents whose content definitions permit a page child. Create “Academy” under Our club and publish it. Customize the navigation bar on Our club and change the Site identity. Publishing that layout also changes Academy. Its sidebar and footer continue to follow Home. The new page inherits the access restrictions of Our club.

#### What travels down the tree?

| Page | Change on that page | What visitors see after publishing |
|---|---|---|
| Home | Add a navigation bar, a content panel and a link strip | A club header, sidebar and footer become the site defaults. |
| Players | Add the weekend announcement for the branch | All the Home sections plus the announcement. |
| Player profile | Replace the inherited sidebar with a player panel | The announcement and the Home header and footer remain linked. The panel can show related players. |
| News | Hide the sidebar on this page only | Full-width stories here. Children can still use the Home sidebar. |

**Layout** controls the sections around the page body. **Blocks** controls page-specific material, including the roster query, player banner and biography. These stay on their own page. The app mount also accepts layout sections around its custom screen. Content items without a route can supply data, such as menu links, without introducing a website layout.

The demo offers **Above content**, **Beside content** and **Below content** as positions in its page template. Each accepts any number of sections. Each section has its own settings, order and blocks. The demo appends a new section to the chosen position. Use the arrows to change its order. Changing the position of a navigation bar preserves its menu reference. On a narrow screen the side column moves below the body. Empty sections and empty columns disappear. Other projects can register different positions in code.

#### Editor actions

- **Add section** creates a new instance. The demo includes Navigation bar, Announcement, Content panel, Card grid and Link strip. Each accepts Menu blocks. Multiple instances of the same type have independent IDs and settings.
- **Open source** takes the editor to the page supplying an inherited section. A change there can affect many pages.
- **Customize** starts with a copy of that section's published settings and blocks, retaining the section ID and referenced records and menus. Keep a reference to the original menu to receive menu updates. Select a different menu to change the links independently. Pending ancestor edits stay private.
- **Hide** suppresses an inherited section. **Restore** removes the suppression. **Restore inheritance** discards a local override and follows the parent again.
- **Settings** changes the editor label, position and scope. **This page and descendants** makes the change the new branch default. **This page only** skips the change on every descendant, which continues from the next applicable ancestor. Scope applies to additions, overrides and hides. A separate local section is the simplest way to add a notice without detaching existing sections.

#### Resolution and publication

1. Walk from the root to the requested page using the content tree. Match instances by stable ID even if names, positions or types repeat. Skip page-only changes on ancestors. Add or replace instances, or remove hidden ones from the result. A closer override can reintroduce a hidden section.
2. Sort the resulting instances by position, rank and stable ID. Reorder only the selected instance. Keep source page and revision IDs for diagnostics. Evaluate the destination page's context and visitor access before rendering blocks.
3. **Publish layout** releases all local section changes on an already published page. **Publish page** includes those changes with the page content and properties. Neither action publishes ancestor drafts, menu drafts or player drafts. **Publish menu** changes links wherever that menu is used. Compare the before and after layouts of published descendants and list affected pages before committing. One dynamic page may represent many URLs.
4. In production, store local edits and hide markers on immutable layout revisions. Pin each revision used for the release preview. Recheck dependencies and permissions at commit, invalidate affected descendants through the outbox and keep a rollback history. A page move must preview both URL and inheritance changes. Preserve local overrides when a parent removes the original section and flag them for review. Ignore stale hide markers.


### Page editor

- **Left tree.** Lazy-load children, keep the current path expanded and show a page-type icon, a separate state marker and a readable status. Search by item name, path or type. A dynamic page shows its route pattern and a link to its collection. “Add child” lists only definitions legal under this parent. Provide keyboard commands for moving nodes with a redirect impact preview.
- **Action bar.** Keep title, route, state, Save draft, Publish page and Delete visible. Show the impact count for a shared page. Offer History, Compare, Unpublish and Restore under More. Move deleted nodes to Trash. Check child routes, redirects and inbound links first. Removing a dynamic route never deletes records.
- **Blocks.** Display page-specific content in code order. Each shows the required or optional state, limits, allowed blocks and a plain-language explanation for locked items. Block cards show the configured heading, source and summary. Support drag, Move up/down, duplicate and remove where allowed. Mark values as “This page”, “Current player” or “Shared item”. Opening a shared item lists its other uses.
- **Layout.** Show effective sections by position with their source, local changes, scope and block count. Make the affected pages visible before publishing.
- **Properties.** Separate the internal tree label, public title, path segment, meta description, social image, navigation visibility and indexing. Show sample metadata and canonical URL for the selected player. A developer supplies safe tokens such as `{player.name}` and `{site.name}`. No template execution in a text field.
- **Access.** Choose the website audience, inspect inherited restrictions and test a member or guest preview. The page editor cannot grant CMS access.
- **Preview.** Keep it alongside Blocks on wide screens and in a dedicated tab on small screens. Use the same server renderer, components, CSS, asset transforms and breakpoints as production. Offer direct editing in Draft for developer-approved fields and a link to the owning form for more involved changes. Distinguish a preview's device width from a site-wide setting.

**Example of a useful error**<br>
“Player banner needs a published jersey image. Choose another image or publish Kit 10.” Link directly to the affected field. Allow an incomplete draft to be saved.

### Website search and sidebars

A sidebar is one or more sections beside the body. The Home example uses a content panel with Search and Quick links. Website search and staff search stay separate.

**Try it.** Open **Content → News → Layout → Sidebar**, choose **Customize** and use **Add block** to add a Featured player. Move it above Quick links. Select **Settings** on that section to limit it to this page. Switch to **Visit us** to confirm that its sidebar continues to follow Home. On Player profile, open Layout and edit the sidebar Search block. Choose **Players only** and try “Maya”. The default navigation bar still searches the whole site.

This combines [Orchard Core’s placement rules](https://docs.orchardcore.net/en/latest/reference/modules/Layers/) with the option to detach a copy from a [WordPress synced pattern](https://wordpress.org/documentation/article/reusable-blocks/). The prototype adds parent defaults and section-level overrides.

#### Which blocks fit?

| Block in the prototype | Editor choice | Visitor behavior |
|---|---|---|
| Search | Heading and Whole site, Pages only or Players only | Suggest up to three results, then offer the full list. |
| Menu | Choose a published menu from the content tree | Display its nested links, respecting access and publication. |
| Quick links | Pick pages by name | Resolve published URLs and titles, skipping unavailable targets. |
| Related players | Limit to 1–5 players. A custom profile sidebar can match position. | Use the current published profile, exclude that player and hide an empty list. |
| Featured player | Select a record | Show the published player and jersey with a link to their profile. |
| Text callout | Heading and short message | Display a notice for everyone with page access, members or coaches. |
| Team Planner | Coach-only app shortcut | Show the link when the module is enabled and the visitor can open it. |

The demo allows up to five blocks per layout section and limits Search and Team Planner to one each per section. Use Layout to manage those blocks. Draft preview offers a pencil for local blocks and a link icon to customize an inherited section. Hidden blocks remain editable in Layout. A custom app could contribute a standings table, event signup or a member's next appointment through the same block contract. Check the page, block audience, referenced record and app permissions together.

#### One website search service

Use a `SearchBox` block in any approved section and a `SearchResults` block on a code-defined results page. The header search button calls the same service. A URL such as `/search?q=midfielder&scope=players` supports sharing, paging and browser navigation. The HTML demo opens a results dialog and follows hits to Published preview. Search and sidebar links always use published destinations, including inside Draft preview.

1. **Choose sources in code.** Register an `ISearchSource` for pages, each searchable collection and each opt-in app. Emit a document for a published destination with a stable ID, site, language, source, route reference, revision, title, approved searchable text and access policy. Give each player one result linking to its dynamic profile. Skip the template, repeated sidebar text, staff accounts and unapproved fields. A field being visible in a form does not opt it into search.
2. **Enforce access before disclosure.** `ISiteSearch` validates the scope and applies the current website visitor's access, including ancestors and module state, before returning suggestions, counts, snippets or results. Recheck at the destination. If a source cannot enforce access during search, exclude it until it can. A CMS login grants no extra website results. See [OWASP’s authorization guidance](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html).
3. **Start with portable storage.** Maintain `SearchDocument` and indexed, normalized `SearchTerm` rows in the chosen CMS database. Use parameterized queries, bounded input and paging. Rank exact titles and title prefixes ahead of body matches. Use the same contract tests on SQL Server, MySQL, PostgreSQL and SQLite. A larger site can replace the provider without changing the blocks.
4. **Keep results current.** Queue reindexing through the transactional outbox on publish, move, unpublish and access changes. Suppress stale or revoked results immediately using the current published revision and permissions. Invalidate dependent pages on shared changes. Keep personalized responses out of shared caches.

**Release check.** As a guest, “Harbor Park” should return Fixtures and Visit us in whole-site search and no results in Players only. A draft-only player should never appear. Verify that a coach can find Team Planner and that revoking the coach role removes the result and shortcut immediately. Repeat with a stale index, a changed parent restriction and a disabled module.

### Database

Use “Database” in navigation and “collection” for a named set of records. Connection strings and access to server tables stay with developers.

1. **Find.** Each collection opens to a paged grid with search, sortable columns, quick filters, saved views and row actions. Preserve the grid state when returning from a record. On phones use a summary row with Preview and Edit. Start with All players, Unpublished edits and Missing artwork.
2. **Edit.** Generate a form with tabs or groups, help text, sensible defaults and inline validation. A Player has identity, roster details, media and biography. A Season statistics row links to a Player and a Season with one row per pair. The prototype flattens one season onto the player to keep the example short.
3. **Manage fields.** A collection manager can create a collection from a blank list or a template. Select its display field, optional unique slug and default view. Add Short text, Rich text, Number, Date, Choice, Toggle, Asset or Relation fields. Show a live sample form next to the field list. Support label, help, order, validation and searchability. Private fields start excluded from public bindings. Show the impact of changing field type or visibility before applying it.
4. **Use on site.** Offer “Preview as…” for compatible dynamic pages, “Where used” and “Create detail page” if a compatible developer definition exists. If several detail pages are available, designate one canonical destination per collection, site and language. Ask for a choice when the intended destination is ambiguous.

**Resolve code-first versus editable fields explicitly.** Developers may register required fields such as `player.slug`, `player.name` and `player.position`. Mark them with a lock and explain the consuming components. Managers can add optional fields with immutable IDs. Generic blocks can bind to compatible, publicly approved fields. A strongly typed block can depend on an optional field only after a developer adopts its existing ID into the code contract. Renaming a label leaves every binding intact. Archiving keeps old revisions readable. A type change requires a dry run with incompatible rows and affected bindings, followed by an explicit migration or a new field.

### Field types and reusable editors

**A field describes a value and its rules.** Its editor determines how someone supplies the value. The developer's view determines how the site displays it. For example, Preferred foot can be three radio buttons in the record form, a compact dropdown in preview and a word on the public site. All three use the same stored choice ID.

This follows the distinction between configured data types and [Umbraco property editors](https://docs.umbraco.com/umbraco-cms/13.latest/fundamentals/data/data-types). [Payload fields](https://payloadcms.com/docs/fields/overview) also provide useful examples of validation, permissions and conditional display.

Use a shared field registry for page properties, block settings, records, asset metadata, member profile extensions and module settings. Each use declares its own owner, allowed operations and public visibility. For example, a member's email and a public contact address could use the same email editor. Only the latter should be eligible for a public block.

| Field family | Stored value and useful rules | Draft preview interaction |
|---|---|---|
| Short and long text | Plain string, length, required state, optional localization | Type directly in the heading or paragraph. Preserve line breaks in multi-line text. |
| Rich text | Versioned document with allowed elements, marks, internal links and embedded asset IDs | Focused editor with a restricted toolbar. No raw HTML or styles. |
| Whole number, decimal | Integer or exact decimal with range, precision, scale and optional unit | Number input with bounds. A jersey number and a percentage use different constraints. |
| Boolean | True, false or unset when optional | Yes / No / Unspecified. A required boolean can use a switch. |
| Choice and multiple choice | Stable option IDs and labels, optional min/max selection count | Dropdown, radio group or checklist. Rename an option without rewriting every record. |
| Date, local time, instant | Date-only, time-only or UTC instant with display time zone | Appropriate picker. A calendar date never shifts across time zones. |
| URL, email, telephone | Validated string, with allowed schemes for URLs | Focused input. Open or follow links in browse mode. |
| Slug and internal link | Unique normalized route segment or stable page/record reference with optional anchor | Open route properties for slugs and redirect impact. Use a destination picker for links. |
| Asset, gallery | One or more DAM references plus placement-specific alt text, crop and caption | Choose or reorder approved assets. Editing an asset's shared metadata is a separate action. |
| Record reference and list | Collection key and stable item IDs with cardinality and scope checks | Search for a replacement reference. Offer a separate action to edit the linked record. |
| Group and repeater | Named subfields or an ordered list of items, each with a stable instance ID | Open a panel to edit or reorder items. The developer owns the repeated markup. |
| Calculated and external | Read model supplied by code, such as goals per game or imported results | Show the source, and link to permitted inputs. Keep the result read-only by default. |

**Start small.** The prototype offers ten manager-created field types in **Database → Manage fields → Add field**. These are Short text, Long text, Whole number, Decimal, Date, Yes / No, Single choice, Web address, Media asset and Player reference. Slug is a developer-defined field. The remaining rows describe the production roadmap. The demo limits decimals to two fractional digits and uses JavaScript numbers. The production decimal type needs a defined precision and a lossless representation on all four databases.

**Try a new field.** Add Preferred foot as Single choice. Review the sample form and select **Allow use in page blocks**. On Player profile, choose Blocks → Add block → Player field and bind it to Preferred foot. In Draft, select **Edit in preview** and fill the empty value for one player. The block is shared. Its value belongs to the selected player.

**What to register**

- **Value type.** An immutable key and version, typed value, serialization, normalization, validation, approved query operators, indexing and migration. Preserve zero, false, empty and absent values according to the schema. Use a fixed field ID even if the label changes.
- **Field definition.** Owner and field ID, type, label, hint, constraints, defaults, scope, localization, read/write policy, public projection and search flags. Defaults apply on creation. A public binding requires explicit approval. An editor's ability to see a field in a form grants no delivery rights.
- **Editor.** One or more compatible controls, optional display conditions, regular and preview interaction, keyboard behavior and sample form. Hiding a control is a convenience. Check all writes on the server, including hidden, locked and conditional fields.
- **Rendering.** A typed Razor model and optional formatting helper. The same stored value can produce a card title, link or detail view. A package can register a new control for an existing type, such as a position picker on a soccer pitch, without adding a new storage format.

**When fields change.** Allow label, hint and editor changes compatible with the type. Show usage, affected item counts and a sample conversion before making data required, narrowing a range, deleting a choice or changing a type. Preserve old schemas for historical revisions. Block an ordinary visibility change that would break a binding. For an urgent privacy change, revoke delivery first, suppress dependent output and purge cached results, then repair the bindings.

### Media · digital asset management

Keep files in an asset store and metadata in the CMS. Use folders or collections, tags, type/dimension filters, bulk upload, duplicate detection, previews and a usage panel. Support images, video, audio and documents. Start with image renditions and video posters, captions and playback. Defer video transcoding infrastructure until needed.

Give each asset a stable identity and versioned originals. Store a focal point, default alt text, credit, rights expiry and replace history. Allow alt text or a decorative flag per placement. [Kentico's focal point and crop model](https://docs.kentico.com/documentation/business-users/content-hub/content-item-assets) is a useful reference. Show affected pages and records before replacing a published version. Block deletion while published content depends on it. Distinguish hard references from possible appearances through a query.

### People

Show Website members and CMS staff in separate directories. Give each its own permissions, search, actions and audit history. A membership manager can review verification status, assign approved groups and suspend site membership. Staff invitations and role grants require a separate staff administration policy. See section 6 for the account lifecycle.

### Settings and extensions

Provide General, Routing, Media, Roles, Apps, Audit and Diagnostics. Apps shows installed modules, version, route, data access, configuration and enablement per site. A module registers its own group, schema, defaults, validation, permission, scope and change handler. Example **Club identity** provides a display name, crest and season. Render the form using the same field registry as records. Apply site-specific overrides over deployment defaults, display the effective value and retain history. Keep secrets in deployment configuration. The site administrator can see connection health without retrieving credentials.

## 4. How pages get data

Support four explicit data sources on a block. The developer chooses which ones are legal. The generated editor exposes only compatible choices.

| Source | Example | Stored in the page revision |
|---|---|---|
| Local value | Heading “Meet the player” | The text |
| Selected item | Featured player | Collection and stable record ID |
| Current route item | Biography on `/players/{slug}` | A binding to the current player's biography field |
| Collection query | Highest scoring forwards | Validated filter, order, limit, fields, view and link destination |

**List example.** On Players, add a Player list block. Choose Players → Position is Forward → Goals descending → maximum 10 → Cards → link to Player profile. Show the match count and the first few items before applying. The developer supplies the card markup and a safe projection of fields. For stats stored separately, expose a named query such as `TopScorers(season, position, limit)` that knows how to join players and totals. A saved public query gets its own version or is copied into the page revision. Admin presets cannot alter it.

Compile a small typed filter model to parameterized queries. Whitelist fields, operators, projections and joins. Restrict filterable fields to avoid inferring private data from counts or ordering. Always apply site, visibility and permission filters before user criteria. Enforce pagination, a deterministic ID tie-breaker, query depth and execution limits. Batch related records. Provide distinct empty, loading and error states.

**Detail example.** Create one Player profile child under Players. Its developer definition declares the compatible collection and unique route key. Bind it to Players once. Editors never choose a permanent player for that node.

1. Match site and language, then a published literal path, then a single declared dynamic route. Reserve infrastructure prefixes. Reject ambiguous patterns and literal/slug collisions on publish.
2. Resolve the normalized slug against the appropriate collection's **published** lookup. Resolve exactly one record or return 404. A draft rename leaves the old address live. On publish, move the address and create a redirect from the previous URL if available.
3. Render the page revision with a strongly typed current record. Resolve links by immutable IDs. Include only published, public, canonical records in sitemaps. A list filter must never serve as an authorization check for the detail URL.

### Make preview a publish rehearsal

| Preview mode | Page | Player or query | Nia after editing a heading |
|---|---|---|---|
| Draft | Working page | Authorized draft, with published fallback | New heading, 6 goals |
| Page only | Working page | Currently published | New heading, 5 goals |
| Published | Currently published | Currently published | Old heading, 5 goals |

Draft preview shows the working page, ancestor layout drafts and menu drafts. Page only uses the working page with published ancestor layouts and menus. Published uses live versions for all of them. Publishing a page cannot release pending shared edits. A menu link always opens the published destination in the prototype.

A draft-only player has no public profile. Page only and Published show that explicitly. An editor may switch players via a searchable picker, previous/next or recent choices. Remember this selection per editor and page. It must never become the page's binding. Offer Edit player in a side panel with a separate Save draft and Publish player. Return to the same player, viewport and scroll position.

### Editing from preview

A profile can look like a single document while its parts belong to different owners. **Editing a value should change the item that supplied it.** The preview needs to identify that item before the editor commits a change.

| What the editor selects | Owner and scope | Action |
|---|---|---|
| “About the player” | Biography block on the shared page, every profile | Type in place, Apply to page, then Save draft. |
| Maya's biography or hometown | Maya's Players record, anywhere that record is used | Type in place and Save player draft. |
| Goals | Selected player's editable season totals | Show the numeric editor, range and season. If derived from match events, offer the source instead. |
| Jersey artwork | Asset reference on the selected record | Choose a different kit. The file and other players stay unchanged. |
| Player card in a list | One result of the query | Open its owning record. A separate Edit player list settings action changes the query on the page. |
| A club name reused across the site | Site settings | Show its origin and offer Open settings for authorized staff. |
| Attendance total or a form in Team Planner | App-owned state | Keep outside CMS visual editing. A module may explicitly expose a content field with its own policy. |

**Interaction.** Preview opens in browse mode. Draft offers **Edit in preview**. Outlines and accessible labels identify the editable sources. Select a target with the mouse, touch or keyboard. The focused editor names the field and owner. Enter applies short text, Ctrl/Cmd+Enter applies a paragraph, and Escape cancels. Offer the same actions as buttons. A draft-only placeholder lets authors fill a missing value. Keep placeholders out of published HTML. Return focus to the edited control and preserve the selected player and device width.

The prototype uses purple for shared page content and teal for individual player values. **Apply to page** updates the working page, which still needs Save draft. **Save player draft** writes only to that player's draft. Page only and Published are read-only comparison surfaces for CMS fields. Publishing remains an explicit action on the owner. Live app actions, form submissions and email delivery are excluded from editorial preview.

[Optimizely's inline and floating editors](https://docs.optimizely.com/cms-13/docs/ui-wrapper-types), [Kentico's inline widget editors](https://docs.kentico.com/13/developing-websites/page-builder-development/developing-widgets/creating-inline-editors-for-widget-properties) and [Sanity's document and field mapping](https://www.sanity.io/docs/visual-editing/visual-editing-overlays) are useful precedents. Keep the code-first layout contract. The editor can replace permitted values or configure approved blocks. Spacing, markup and arbitrary styles stay in code.

**Proposed .NET integration.** The developer marks editable bindings as part of the Razor view. This example illustrates the contract for the Biography block.

```cshtml
@model PlayerBiographyView
<h3 @Html.EditTarget(Model.Block, "heading")>@Model.Block.Heading</h3>
<p @Html.EditTarget(Model.Player, "biography")>@Model.Player.Biography</p>
```

In delivery mode the helper emits nothing. In authorized preview it registers a target and emits a short, opaque identifier. Use the registered field type to choose the editor. If the output is a combined name, a formatted date or a computed result, edit its original typed inputs. Never parse display text to recover an editable value.

1. **Map.** Resolve the target to a site, language, owner kind and ID, field ID, expected revision and any block or repeater instance IDs. Keep the mapping server-side within the short-lived preview session. Sorting a roster or moving a block cannot change a target's owner.
2. **Authorize.** The staff session controls editorial writes. A simulated member can affect visibility only. Resolve the target again on each write and enforce site, branch, record and field policies, current binding and draft status. Reject unknown or expired targets. Protect cookie-backed requests against forgery. Do not accept client-supplied property paths as write authority.
3. **Apply.** Route the typed value through the existing page or record command, with the same validation and concurrency checks as the full form. A stale revision prompts compare and reapply. Keep entered text available on validation failure. Record the owner, field, actor and revision in audit history.
4. **Refresh.** Render from the new draft, updating repeated occurrences together. When an edited item stops matching a query, explain why it left the list and offer Open record. Keep page and record undo, save status and publishing independent.

**Acceptance checks.** Edit a heading and switch players. The heading follows the page. Edit a player's goals to zero and switch players. The zero stays with the original record. Confirm the three comparison modes, a missing value, keyboard cancellation, a private field, a denied record, a deleted target, a simultaneous edit and a disabled app. Verify no editorial target metadata or private values reach the public response.

**Publishing rules**

- Save creates an immutable revision. Publish validates the expected draft and published pointer, records the actor, advances just the chosen pointer and updates lookup indexes in one transaction. A stale editor gets a conflict view and a choice to compare or reapply. Rollback creates a new draft from an old revision.
- Before publishing, summarize scope, URL changes, affected records, missing dependencies and queued actions. If a required fixed reference is draft-only, block publication and link to it. Re-run validation at publish time. Dynamic results can change between preview and publication.
- Publishing a record refreshes its detail view and matching lists, including those it just entered or left. Start with collection-wide list invalidation for correctness. Write invalidation events to an outbox in the same transaction and make consumers idempotent. A release that publishes several specific revisions together is a later feature.
- A shared page revision can change the order and configuration allowed by its current code definition. Deploying changed Razor or CSS can affect all existing pages immediately. Display the renderer build in diagnostics and review visual changes in staging. Content rollback cannot restore old compiled markup.

**Preview boundary.** Use a short-lived server-side preview session bound to the editor, site, authorized revisions and record ID. Render through a private endpoint with authorization checks, cache bypass, `Cache-Control: private, no-store` and `X-Robots-Tag: noindex`. Keep draft assets private too. Disable production analytics and form submissions in preview. Ignore arbitrary public draft switches. Private and personalized responses bypass the shared cache. For public pages use published revisions and include site, language, route, record, query and relevant version identifiers in cache keys. See [ASP.NET Core output caching](https://learn.microsoft.com/aspnet/core/performance/caching/output).

## 5. Proposed .NET design

Start as a modular monolith on **ASP.NET Core 10 LTS**, with Razor views for the public site, an admin UI calling application services via typed HTTP endpoints and a background worker for renditions, indexing and invalidation. [.NET support policy](https://learn.microsoft.com/en-us/dotnet/core/releases-and-support) lists .NET 10 as LTS. Keep delivery and admin authorization separate even when they run in the same host.

| Module | Responsible for |
|---|---|
| Definitions | Discover registered types, validate contracts, generate a versioned manifest and compare it with stored content. |
| Authoring | Typed content tree, menus, layout inheritance, block commands, field schema, records, draft validation and revision history. |
| Delivery | Route resolution, query compilation, rendering, links, published read models and preview context. |
| Website search | Source registration, published documents, access filtering, ranking and index updates. |
| Media | Asset metadata, private originals, public renditions, reference tracking and jobs. |
| Administration | Staff identity, staff policies, site settings, extension navigation and audit. |
| Membership | Website registration, member login, site memberships, groups and access checks. |
| Apps | Module registration, dependencies, route mounts, per-site activation and service contracts. |
| Persistence | Provider migrations, transactions, concurrency, lookup indexes and outbox. |

### What a developer writes

This example sketches the proposed API. In this example `Player` is the read model exposed by the Players collection. A project can have both fixed, code-seeded items and editor-created instances of allowed types. Register tree types through a common content definition. The `Page` helper adds a route and view. A plain `Content` definition has no route unless the developer explicitly adds that capability.

```csharp
var cms = builder.Services.AddOakhaven();

cms.Content("club.menu", m =>
{
    m.Icon("menu").Editor<MenuEditor>();
    m.AllowChild("club.menu-item");
    m.PublishWithDescendants();
});

cms.Content("club.menu-item", i =>
{
    i.Icon("link").Editor<MenuItemEditor>();
    i.RequiredText("label");
    i.Destination("target", allowGroup: true);
    i.AllowChild("club.menu-item");
});

// The layout template defines the positions. Every page using it can add
// repeated instances of any registered section type to any position.
cms.Layout("club.site", layout =>
{
    layout.Positions("before", "beside", "after");
    layout.InheritFromParent();
    layout.RegisterSection("club.nav", s => s.View("NavigationBar")
        .Allow<SiteIdentity, MenuBlock, SearchBox, TextCallout, PlannerShortcut>().Max(5));
    layout.RegisterSection("club.notice", s => s.View("Announcement")
        .Allow<TextCallout, MenuBlock, QuickLinks, PlannerShortcut>().Max(5));
    layout.RegisterSection("club.panel", s => s.View("Panel")
        .Allow<SearchBox, MenuBlock, QuickLinks, RelatedPlayers, FeaturedPlayer>()
        .Allow<TextCallout, PlannerShortcut>().Max(5));
    layout.RegisterSection("club.grid", s => s.View("CardGrid")
        .Allow<SearchBox, MenuBlock, QuickLinks, RelatedPlayers, FeaturedPlayer>()
        .Allow<TextCallout, PlannerShortcut>().Max(5));
    layout.RegisterSection("club.strip", s => s.View("LinkStrip")
        .Allow<SiteIdentity, MenuBlock, QuickLinks, TextCallout, SearchBox>()
        .Allow<PlannerShortcut, CopyrightLine>().Max(5));
});

cms.Collection<Player>("club.players", c =>
{
    c.DisplayName(x => x.Name);
    c.UniqueSlug("slug", x => x.Slug);
    c.Required("name", x => x.Name);
    c.Required("position", x => x.Position);
    c.AllowOptionalFields();
});

cms.Page("club.roster", p =>
{
    p.Icon("people").View("Roster").Layout("club.site");
    p.AllowChild("club.menu");
    p.AllowChild("club.player-profile");
    p.Section("main", s => s.Allow<RichText, PlayerList>().Max(6));
});

cms.Page("club.player-profile", p =>
{
    p.Icon("profile").View("PlayerProfile").Layout("club.site");
    p.Detail<Player>("club.players", "{slug}");
    p.Section("profile-banner", s => s.RequireOne<PlayerBanner>());
    p.Section("main", s => s
        .Allow<SeasonStats, PlayerBio, RichText, PlayerField>()
        .AtMostOne<SeasonStats>().AtMostOne<PlayerBio>().Max(6));
});

cms.SeedPage("roster", type: "club.roster", parent: "home", segment: "players");
cms.SeedPage("profile", type: "club.player-profile", parent: "roster");
cms.Settings<ClubIdentity>("club.identity", permission: "club.settings.edit");
```

The example permits menus under the roster. Other definitions can opt in with the same child rule. The layout resolves the ordered instances for each position. The page definition keeps its own required banner and primary blocks. A `MenuBlock` stores the ID of the selected menu and asks the navigation service for the visible links. A non-routable definition needs an editor and a delivery contract for its consumers. It needs no page view, slug, SEO fields or public endpoint.

The seed runs by stable key and creates missing nodes during an explicit migration. It never overwrites an editor's saved copy on restart. Exact per-site hierarchy can also be locked in code. Each content definition controls which child types can be created underneath it.

```cshtml
@model DetailPage<Player>
@await Html.CmsLayoutPositionAsync("before", Model)
<article class="player">
    <header class="player__banner">
        @await Html.CmsSectionAsync("profile-banner", Model)
    </header>
    <div class="player__body">
        <div class="player__main">
            @await Html.CmsSectionAsync("main", Model)
        </div>
        @if (Model.HasVisibleSections("beside"))
        {
            <aside aria-label="More from the club">
                @await Html.CmsLayoutPositionAsync("beside", Model)
            </aside>
        }
    </div>
</article>
@await Html.CmsLayoutPositionAsync("after", Model)
```

```css
.player { container-type: inline-size; }
.player__body {
    display: grid;
    gap: clamp(1rem, 3vw, 2.5rem);
    max-inline-size: 70rem;
    margin-inline: auto;
}
.player__body > * { min-inline-size: 0; }
@container (min-width: 44rem) {
    .player__body:has(> aside) {
        grid-template-columns: minmax(0, 1fr) minmax(14rem, 28%);
    }
}
```

Resolve the visible block list once per request. `HasVisibleSections` and the renderer use that same list after evaluating audience rules and empty data sources. When the list is empty, the view omits the aside and the main column takes the available width.

A reusable section can own a Razor partial and stylesheet. Each block registers a stable key, version, typed settings, compatible context, admin editor, summary, renderer and validator. The renderer receives only data authorized for its context. The editor cannot inject templates, SQL, JavaScript or unrestricted CSS. Use structured rich text with an allowlist for elements, links and attributes.

**Definition upgrades.** Generate a manifest in CI. Validate unique keys, parent rules, route ambiguity, missing views and incompatible block/field bindings. Compare with persisted usage before deployment. Preserve existing values on a label or class rename. When replacing a section, provide an explicit old-to-new key migration, preview affected pages, back up and rehearse restore first. Keep a compatible reader for historical revisions. Missing block definitions must retain their payload and surface a repair warning. Stop an incompatible deployment before it can break live rendering.

### Database portability

**Working assumption.** An installation chooses SQL Server, MySQL, PostgreSQL or SQLite for its primary CMS store. Authors may create many logical collections in that store. If existing application databases must be connected simultaneously, add named data-source adapters with their own credentials, search, permissions and capability flags. Begin read-only. Editing external rows requires an explicit write contract and concurrency policy. Do not promise atomic publishing across unrelated systems.

| Stored objects | Purpose and constraints |
|---|---|
| `Site`, `ContentItem`, `ContentRevision` | Stable identity, type and draft/live pointers. Immutable revisions capture the parent, order and typed payload so moving a draft leaves published structure intact. A page payload includes section IDs, ordered blocks and block versions. |
| `MenuRevision`, `MenuItemReference` | A menu revision pins its ordered child revisions, labels and typed destinations. Index reverse links for impact checks. Publish the tree with one atomic pointer change. |
| `LayoutRevision`, `SectionInstance` | A page owns draft and live layout pointers. Persist local instances, overrides and hide markers by stable ID, with scope, type key, position, rank and ordered blocks. Track ancestor dependencies for invalidation. |
| `Collection`, `SchemaRevision`, `Field` | Record schema, field IDs, types, editor configuration, exposure rules and version. |
| `Record`, `RecordRevision` | Identity, collection, draft/live pointers, schema version and validated values. Relationships use stable IDs. |
| `Route`, `SlugIndex`, `Redirect` | Only routable types get entries. Store unique paths and route keys scoped by site and language. Keep draft lookups separate. Enforce uniqueness in the database as well as the editor. |
| `FieldIndex`, `RelationIndex` | Typed, indexed values for selected fields, keyed by collection, visibility, field, value and record. Maintain by revision. |
| `Asset`, `AssetVersion`, `Usage` | File references, renditions, metadata and reverse references by owning revision. Track query dependencies by collection. |
| `SettingRevision`, `AuditEvent`, `Outbox` | Versioned settings, actor and action history, retryable background events. |

Use relational tables for identity and integrity. Store evolving block and record payloads as versioned JSON with portable text serialization. Use typed index rows for fields enabled for sorting or filtering. This avoids per-field DDL and reliance on vendor JSON operators. It costs extra writes and makes complex joins harder. For high-volume stats, use a dedicated typed projection such as `PlayerSeasonTotals` with an indexed player/season key. Avoid indexing every property or scanning JSON on each request.

**Provider strategy.** For an independent host, trial EF Core for the stable tables with a separate migration set per provider. Use Microsoft's SQL Server and SQLite providers, Npgsql for PostgreSQL and evaluate Oracle's MySQL provider against the pinned EF version. [Provider versions vary by release](https://learn.microsoft.com/en-us/ef/core/providers/) and [migration generation targets the active provider](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/providers). An alternative worth testing is YesSql for documents and indexes. Pick one persistence approach after the same four-engine experiment. Provider availability alone does not establish compatibility.

- Normalize slugs consistently in application code. Check collation, case, accents and Unicode normalization with real uniqueness tests. Use application-managed concurrency tokens, UTC instants and explicit decimal precision. Avoid making SQL Server `rowversion` or provider-specific full-text search part of the shared contract.
- Test clean installation, previous-version upgrades, concurrent publication, search/sort/null semantics, relationship queries, backup/restore and index rebuilds on all four engines. Include SQLite write contention and MySQL index-length limits. Document tested provider and server versions. Run a sample export/import with immutable IDs to detect data loss.
- Plan for additive migrations and explicit backfills. Build newly enabled indexes before allowing a public query to depend on them. Measure the real roster query on 10,000 and 100,000 sample records. Check both query plans and the number of calls per page before tuning.

### Permission and asset boundaries

An author may edit an assigned branch or collection. A publisher may release it. A collection manager may change optional fields. A media manager may approve assets. An administrator delegates permissions and manages settings. A developer deploys code. These are independently grantable capabilities. Apply field, record and site permissions to list counts, pickers, exports and previews as well as writes.

Use ASP.NET Core authentication, anti-forgery protection on cookie-backed writes, server-side validation and audit for destructive actions. Keep originals outside the web root, validate allowed types and actual content, cap size, quarantine pending inspection and serve approved derivatives. Treat active formats such as uploaded SVG separately from trusted application artwork. See [OWASP file upload guidance](https://cheatsheetseries.owasp.org/cheatsheets/File_Upload_Cheat_Sheet.html).

## 6. Registration, private areas and custom apps

**Use two account directories.** Website members sign in to the site and its custom apps. CMS staff sign in to administer the site. Use one identity platform and one physical database by default, with separate account tables, sign-in flows, sessions, permissions and recovery processes. A coach who also edits news may have both accounts. The same email in both conveys no authority.

This follows the distinction between [Umbraco members](https://docs.umbraco.com/umbraco-cms/13.latest/fundamentals/data/members) and [backoffice users](https://docs.umbraco.com/umbraco-cms/13.latest/fundamentals/data/users), and [Kentico members and administration users](https://docs.kentico.com/documentation/business-users/members). It also lets the club replace staff authentication with its corporate identity provider later while keeping member registration unchanged.

### Try it in the prototype

1. Open **Content → Member hub → Create account**. Register the fictional account and simulate email verification. The hub now renders ordinary CMS content.
2. Choose **Try app**. The new member cannot open Team Planner. Choose **Switch member → Sam Rivera · Coach → Sign in**. Mark a player in. Only the simulated attendance count changes.
3. Under **People → Website members**, manage Sam and change the group to Members. Select **Test Team Planner**. The member is still signed in, but the planner no longer opens.
4. Compare Jordan Davis under Website members and CMS staff. Suspend the website account. The staff account stays active. Under **Settings → Apps**, disable Team Planner and open its preview. The route becomes unavailable even for a coach.

The prototype starts inside the CMS as a staff administrator. Every account is fictional. Login, verification, grants and invitations are local simulations. The member selector is a testing tool and must never be a production login method.

### People and permissions

| | Website members | CMS staff |
|---|---|---|
| Entry | `/account/register` and `/account/login` | `/cms/login` or a dedicated administration origin |
| Provisioning | Per-site setting of closed, invitation only or open with verified email | Initial owner provisioned at deployment. Then invitation or approved workforce sign-in, with MFA. |
| Example grant | Members, Coaches for a team, paid subscribers | Editor on News, Media manager, Publisher, Membership manager |
| Rights after registration | Baseline membership for the intended site once active | No public enrollment. A staff access request creates a pending request only. |
| Recovery and suspension | Affect that membership or member account only | Affect that staff account only. Protect the last administrator. |

Treat identity, a site grant and a domain record as three different concepts. A player can appear on a roster without having a login. A parent might be authorized for two players. A coach might work with one team only. Use explicit relationships rather than comparing email, display name or player number.

**Storage proposal**

- `StaffAccount`, `StaffSiteGrant`, `StaffInvitation` and staff-specific login, token and role tables. Scope staff permissions by site and optionally branch or collection.
- `MemberAccount`, `SiteMembership`, `MemberGroup` and `GroupGrant`. Key each membership by member and site, with pending, active or suspended status. A grant records its scope and optional expiry. Baseline membership and elevated groups are separate.
- Separate typed IDs and store prefixes for both directories across all four database providers. Bind external logins to the intended directory and the provider's issuer and subject. Public forms can never set a staff ID, privileged group, approval status or site grant.
- A plugin may own `TeamAssignment(SiteId, MemberId, TeamId, Role)` and `PracticeAttendance(SiteId, PracticeId, PlayerId, State, ChangedByMemberId)`. Keep authentication tables outside the generic Database editor, site queries and exports.

**Why keep them separate?** The tradeoff is a second sign-in and potentially two recovery workflows for dual-role users. A single account with two independent grants can work when every user belongs to one managed workforce. For a public site, independent recovery and revocation are worth the extra account. If single sign-on becomes important, allow both sign-ins to use the same trusted identity provider with explicit provisioning, separate clients and staff MFA. Preserve distinct local grants. Never auto-link accounts by email.

### Sign-in and access enforcement

Use ASP.NET Core Identity for local credential management or a configured external provider. Isolate the two sets of stores and sign-in handlers. Configure explicit `Staff` and `Member` authentication schemes, separate cookie names and distinct token purposes for confirmation, password recovery and invitations. Bind policies to exactly the intended scheme. Never authorize a staff operation using a general “is authenticated” check. See [ASP.NET Core scheme selection](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/limitingidentitybyscheme?view=aspnetcore-10.0).

- **Enrollment.** A visitor registers into the pending state. Use expiring, single-use verification links, generic responses, throttling and separate recovery endpoints. Grant baseline access only after verification and any required approval. Inviting a staff member requires a staff administration permission. Bind the invitation to the intended email, site and allowed role. Record acceptance and MFA enrollment. See [account confirmation and recovery](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/accconfirm?view=aspnetcore-10.0) and [OWASP authentication guidance](https://cheatsheetseries.owasp.org/cheatsheets/Authentication_Cheat_Sheet.html).
- **Sessions.** Prefer a dedicated admin origin with host-only, Secure, HttpOnly cookies and suitable SameSite settings. Use antiforgery checks on cookie-based writes. Validate local return paths. Keep separate sign-outs, with an explicit option to end both sessions. On each protected request validate the active account, site grant and current authorization version against authoritative state. Reject stale or disabled sessions. A group removal should deny the next affected operation. See [cookie validation](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/cookie?view=aspnetcore-10.0) and [OWASP session guidance](https://cheatsheetseries.owasp.org/cheatsheets/Session_Management_Cheat_Sheet.html).
- **Page access.** A page's Access tab shows what it inherits, its own rule and the effective audience after publication. The root starts public. Children can add restrictions. Apply **all** ancestor requirements, the local rule, the module's mandatory policy and resource-specific checks. A given group rule can allow any of several groups. Reject missing policies. Publishing a parent rule change or moving a branch requires impact review, access-management permission and invalidation for all affected descendants. Staff can revoke a member grant immediately, independently of editorial publishing.
- **Entry points.** A browser without a member session goes to member login and returns to the requested local page. A signed-in member without permission sees an access-denied page. APIs return 401 or 403. Hide sensitive resource existence where needed. Apply the same decision to direct URLs, API calls, exports, search, counts, dynamic pages, block data and media downloads. Navigation visibility is only a convenience. See [OWASP authorization guidance](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html).
- **Private delivery.** Exclude protected content from shared caches, sitemaps and public indexes. Gate files and derivatives through an authorized endpoint, outside [public static-file serving](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/static-files?view=aspnetcore-10.0). Recheck access before streaming. Changing a public page to private must also address its linked records and assets, including old cached URLs. Warn when an item still has a public use. Previously downloaded copies cannot be recalled.
- **Preview.** Staff publishing rights do not grant access to real member data. Offer synthetic personas and fixture data, with no production writes or notifications. A live member session is required for real app use. Keep account management distinct from page-editing rights. Log invitations, group changes, policy changes and administrative actions with site, actor type, actor ID and target. Never log credentials or reset links.

### Three ways to extend the site

| Developer need | Integration | Example |
|---|---|---|
| Add a feature to a normal page | Register a typed block and its allowed sections. Authorize the data when the block renders. | Next practice card on Member hub |
| Build a completely custom application | Reserve a route prefix through one **app mount** in the tree. The module owns its screens, subroutes, APIs, business rules and tables. It can use the site layout or its own. | Team Planner at `/members/planner` with `/practices/{id}` below it |
| Add a backoffice tool | Register an admin navigation item and staff-only endpoints with a separate permission. | Attendance report under an optional club administration section |

A module may provide any combination of these. Allow a standalone app host to use just membership, settings and selected services, with no content tree or dashboard dependency. A mounted app needs one tree node irrespective of its route count. Editors can configure the label, navigation, access and approved settings. The module may offer an optional CMS-managed introduction or sidebar.

### Module contract and lifecycle

Package a trusted module as a versioned .NET project or NuGet package, optionally a [Razor Class Library](https://learn.microsoft.com/en-us/aspnet/core/razor-pages/ui-class?view=aspnetcore-10.0). Register it explicitly at startup. Split interfaces into small contracts such as `ICurrentMember`, `ISiteContext`, `IPublishedPlayers`, `IMediaReader`, `IAppSettings<T>` and `IAuditWriter`. A custom app depends on the contracts it consumes. Give it its own persistence context and migrations. Published content readers must enforce site, field and visibility limits. Domain changes such as attendance are independent of page publishing.

Illustrative Oakhaven API for a developer-owned module:

```csharp
var planner = cms.AddModule<TeamPlanner>("club.planner", version: "1.0.0");
planner.UseMemberLogin();
planner.ReadPublished("club.players", fields: ["id", "name", "number", "kit"]);
planner.RegisterSettings<PlannerOptions>("club.planner.settings");
planner.Mount("club.planner.entry", parent: "member-hub", segment: "planner",
              policy: "club.planner.coach");
planner.AddAdminTool("Attendance report", policy: "staff.planner.report");
```

The host binds the mount's policy to the member scheme and checks the site, enabled module and published route. The app gets a protected [route group](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/routing?view=aspnetcore-10.0), including for API subroutes. A coach grant alone cannot authorize every practice. A handler still checks the specific resource with [ASP.NET Core resource authorization](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/resource-based).

```csharp
routes.MapGet("/practices/{id:guid}", async Task<IResult> (
    Guid id, HttpContext http, ISiteContext site,
    IPracticeStore practices, IAuthorizationService authorization) =>
{
    var practice = await practices.FindAsync(site.Id, id);
    if (practice is null) return Results.NotFound();

    var allowed = await authorization.AuthorizeAsync(
        http.User, practice, "club.planner.view-practice");
    if (!allowed.Succeeded) return Results.NotFound();

    return Results.Ok(practice.ToMemberView());
});
```

Register the GET policy handler to check the current member's team assignment. A write requires its own operation check, antiforgery protection and validation of every referenced player against the same site and practice.

**Deployment rules.** Validate package and contract versions, route collisions, required services, policy registration and schema migrations before enabling. Reserve route prefixes ahead of the CMS catch-all. When an app is disabled, its routes must fail closed, jobs stop and data stays intact. Fix or disable dependent blocks explicitly. A public wildcard must never take over the path.

**Trust boundary.** An in-process .NET module is trusted application code. Declared capabilities and narrow interfaces help with review and testing. They cannot sandbox arbitrary assemblies. Keep third-party or independently operated apps in separate processes with scoped APIs, separate credentials and appropriate identity-provider integration. Do not accept executable uploads through the CMS. See [Microsoft's .NET plugin guidance](https://learn.microsoft.com/dotnet/core/tutorials/creating-app-with-plugin-support).

### Release tests for membership and apps

- With a staff-only session, a member-only session, both sessions and neither session, verify each route uses its own identity. Include identical email addresses, password recovery, logout and suspension.
- A pending account, used invitation or expired grant cannot gain access. A public registration cannot assign staff or coaching privileges. A member of one site cannot read another site's data.
- A coach can open their own team's practice but cannot read or change another team's practice by URL, API or export. A removed grant takes effect on the next protected request.
- Tighten a parent rule after a previously public visit. Verify anonymous search, list results, cached pages and private asset URLs. Explicitly identify assets that remain public elsewhere.
- With Team Planner disabled, its entry point, deep links and API remain unavailable. Enable it again and recover attendance. Run module installation and migration tests against all four supported databases.

## 7. Build sequence and acceptance checks

| Milestone | Deliverable | Exit check |
|---|---|---|
| 1 · Prove the model | One code-defined roster, one dynamic profile, one collection, three preview modes. Run a provider spike early. | A developer can deploy the template once. An editor adds the 1,001st player without changing the tree or deploying code. All four engines pass create, read, publish and uniqueness tests. |
| 2 · Authoring | Tree, block editor, typed fields, generated forms, draft preview editing, schema changes, queries, settings registration, media picker, menus, inherited sections and basic website search. | An editor builds a filtered roster, edits one player's data, previews the shared template and explains what each Publish action will change. |
| 3 · Membership and apps | Separate identities, a private member hub and a custom Team Planner using the published roster. | Registration grants only baseline site access. A coach can record attendance without CMS rights. Verify [website search visibility](#website-search-and-sidebars) and the release tests in section 6. |
| 4 · Production readiness | Permissions, draft isolation, history, audit, Trash, redirects, DAM processing, migration checks and provider CI. | Conflicting saves cannot overwrite each other. Private drafts never appear in a public route, cache, search, asset response or sitemap. Backup restoration and upgrade both pass. |
| 5 · Expand from observed needs | Scheduled releases, translations, external sources, richer workflows, advanced search and larger media operations. | Add each feature against a concrete site requirement and repeat the same publishing and access tests. |

### Navigation acceptance checks

- Add a Menu under an allowed page, add a group and nest two links. Verify that the menu has no public path, sitemap entry or standalone search result. Reject an invalid parent or a move into a descendant.
- Place the same menu in a header and footer. Rename and move a link in Draft. Verify the published URL, page title and live menu stay unchanged until the menu is published. Confirm that publishing a page or layout leaves the menu draft alone.
- Override one header and hide a footer. Verify branch and page-only scope across three levels. Check that sibling branches remain unchanged. Restore inheritance and confirm the latest published parent appears. Move the branch and check permissions, section order and cache invalidation.
- Check guest, member and coach views, revoked access, unpublished targets, keyboard disclosure controls, Escape and a narrow phone viewport.

### First usability session

Ask a developer to add a locked section and a settings group without modifying the CMS core. Ask an editor to correct Nia's stats, create a list of forwards, find where a jersey is used, and add Preferred foot to one player's profile. Ask a publisher to explain which heading and goal total visitors will see before clicking Publish page. Watch for any step where someone cannot tell whether a change affects one record or every profile. That is the first design issue to resolve.

**Prototype boundary.** The HTML example implements in-memory interactions with six sample records, a fixed artwork library, editable asset descriptions, example settings, ten optional field types, page and player editing from Draft preview, a typed content tree, nested menus, inherited and page-specific layout sections, and visitor search over published sample pages and players. It simulates publishing, a missing public route, member login and registration, separate staff invitations, group checks, app enablement and practice attendance. It has no real authentication, server routes, durable database, search index, upload pipeline or Razor runtime. The C# contract and all production checks above are proposed work.
