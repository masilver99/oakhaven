# Oakhaven

Oakhaven is an ASP.NET Core 10 Razor Pages CMS. A site is an ordinary ASP.NET Core application. It references these packages, registers its page types, widgets and modules at startup, and adds its own Razor partials, styles and scripts.

**Alpha.** Oakhaven does not upgrade existing databases. A new release can require a fresh data directory, and every package in a site must come from the same release.

| Package | Contents |
| --- | --- |
| `Oakhaven.Core` | Definition contracts: page types, fields, sections, widgets, collections, settings and media |
| `Oakhaven.Authoring` | Drafts, revisions, publication, records, redirects and settings writes |
| `Oakhaven.Delivery` | Published pages, navigation, collections and search |
| `Oakhaven.AspNetCore` | The `/admin` editor, public route handler, media library, Razor helpers and `AddOakhaven` |
| `Oakhaven.Hosting` | Staff and member sign-in, invitations, recovery, account mail, backup commands and startup |
| `Oakhaven.Persistence.EntityFrameworkCore` | The shared EF Core model and stores |
| `Oakhaven.Persistence.Sqlite`, `.SqlServer`, `.Postgres`, `.MySql` | One database provider each, with its migrations |
| `Oakhaven.StarterKit` | Optional shared notice, quotation and FAQ content types and widgets |
| `Oakhaven.TeamPlanner` | Reference member application with its own tables |

A site references `Oakhaven.Hosting`, one persistence provider and any optional modules. The other packages arrive as dependencies.

```xml
<PackageReference Include="Oakhaven.Hosting" Version="0.1.0-alpha.1" />
<PackageReference Include="Oakhaven.Persistence.Sqlite" Version="0.1.0-alpha.1" />
```

```csharp
builder.AddOakhavenHosting(dataDirectory);
builder.Services.AddOakhaven(MySite.Register, new MyModule());
builder.Services.AddOakhavenSqlite(Path.Combine(dataDirectory, "oakhaven.db"));
```

The site supplies the website template and its styles. See the developer guide in the Oakhaven repository for a complete `Program.cs`, registration, Razor views and module persistence.
