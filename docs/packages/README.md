# Oakhaven

Oakhaven is an ASP.NET Core 10 Razor Pages CMS. A site is an ordinary ASP.NET Core application. It references these packages, registers its page types, widgets and modules at startup, and adds its own Razor partials, styles and scripts.

**Alpha.** Oakhaven does not upgrade existing databases. A new release can require a fresh data directory, and every package in a site must come from the same release.

| Package | Contents |
| --- | --- |
| `Oakhaven.Core` | Definition contracts: page types, fields, sections, widgets, collections, settings and media |
| `Oakhaven.Authoring` | Drafts, revisions, publication, records, redirects and settings writes |
| `Oakhaven.Delivery` | Published pages, navigation, collections and search |
| `Oakhaven.AspNetCore` | The `/admin` editor, public route handler, media library, Razor helpers and `AddOakhaven` |
| `Oakhaven.Persistence.EntityFrameworkCore` | The shared EF Core model and stores |
| `Oakhaven.Persistence.Sqlite`, `.SqlServer`, `.Postgres`, `.MySql` | One database provider each, with its migrations |
| `Oakhaven.StarterKit` | Optional shared notice, quotation and FAQ content types and widgets |
| `Oakhaven.TeamPlanner` | Reference member application with its own tables |

A site references `Oakhaven.AspNetCore`, one persistence provider and any optional modules. The other packages arrive as dependencies.

```xml
<PackageReference Include="Oakhaven.AspNetCore" Version="0.1.0-alpha.1" />
<PackageReference Include="Oakhaven.Persistence.Sqlite" Version="0.1.0-alpha.1" />
```

```csharp
builder.Services.AddOakhaven(MySite.Register, new MyModule());
builder.Services.AddOakhavenSqlite(Path.Combine(dataDirectory, "oakhaven.db"));
```

The host still supplies staff and member sign-in, account mail and the website template. See the developer guide in the Oakhaven repository for registration, Razor views and module persistence.
