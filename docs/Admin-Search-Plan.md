# Oakhaven admin search

**Feature plan · December 2026** · Phase 1 implemented · [Current architecture](./Architecture.md#admin-search)

Staff should be able to press **Ctrl+K** on any backoffice screen, type a few letters and open the page, file, setting or screen they want. On a phone, a search icon in the header opens the same dialog.

### Agreed behavior

- Page search covers titles, paths and types. It does not cover body text or field values.
- Member and staff email addresses are searchable by staff who may manage those accounts.
- Search navigates, and offers a few shortcuts that open a create form. It does not publish, delete or change anything itself.
- Setting values are never searched or returned, because some may be sensitive.

## Shared header

Every backoffice screen used to build its own header with different links. The `_AdminHeader` partial replaces them. It draws the links the account may use, the search button and the dialog. The media picker has no header, so it has no search.

The button shows an icon, **Search** and the shortcut. At 930px and below it is a 44px icon beside the logo.

## Sources

`GET /admin/api/search?q=` requires a staff session, accepts up to 100 characters and is never cached. It runs one source after another because they share a database context. Each source returns only what the account may open.

| Source | Matches | Opens | Permission | Phase |
| --- | --- | --- | --- | --- |
| Go to | Screens, module tools, collections and create shortcuts | The screen | Same as the header | 1 |
| Pages and content | Draft title, path, type | The editor | Content scope | 1 |
| Settings | Group name, field name, hint | The field | Settings permission and the group's policy | 1 |
| Media | The library's existing search text | The file in the library | Staff | 2 |
| Records | Name and slug | The record | Collection scope | 2 |
| Members, Staff | Email address | The account list | Manage members, manage staff | 3 |
| Redirects | Old and new address | Redirects | Manage redirects | 3 |
| Trash | Title and path, marked as in Trash | Trash | Trash visible to the account | 3 |

Every term must match. Exact titles rank first, then title prefixes, word starts, other title matches and finally matches in the supporting text. Groups are ordered by their best result.

`RecordStore.Drafts` matches with a plain `Contains`, so case sensitivity depends on the database. The records source needs the `ToUpper` form already used by `RecordStore.Search`, checked on all four providers.

## Dialog

- Arrow keys move, **Enter** opens, **Ctrl+Enter** opens in a new tab and **Escape** closes and restores focus.
- Before typing, it lists the last five items opened from search in this browser, then the screens the account can use.
- It asks before leaving a page with unsaved edits. It stays closed while another dialog is open.
- At 520px and below it fills the screen.

## Phases

1. **Done.** Shared header, dialog, endpoint, and the Go to, Pages and content, and Settings sources.
2. Media and records, with links from each group to the full filtered list.
3. Members, staff, redirects and Trash. A public `AddAdminSearchSource` registration for modules, with Team Planner as the first user.
