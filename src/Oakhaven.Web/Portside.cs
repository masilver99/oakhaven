using Oakhaven.Core;
using Oakhaven.StarterKit;

namespace Oakhaven.Web;

public sealed record ClubIdentity(string Name, string Tagline);

internal static class Portside
{
    public static void Register(PageDefinitionsBuilder cms)
    {
        cms.Settings<ClubIdentity>("club.identity", "Club identity", "club.settings.edit", [
            new("name", "Club name", "Identity", Required: true),
            new("tagline", "Footer tagline", "Identity")
        ], new Dictionary<string, string> { ["name"] = "Portside FC", ["tagline"] = "Community football" },
            values => new(values["name"], values["tagline"]),
            club => club.Name.Length > 80 ? "Keep the club name to 80 characters." : null);

        var link = new PropertyGroup("Related link",
            new("linkUrl", "Web address", Input: "url", Hint: "Include https:// or http://."),
            new("linkLabel", "Link text"),
            new("newTab", "Open in new tab", Input: "boolean"));
        Field[] destination = [
            new("label", "Label", Required: true),
            new("destination", "Destination", Input: "link", Required: true)
        ];
        var links = new Field("links", "Links", "Navigation", "repeater", MaxRows: 12,
            Children: [..destination, new("children", "Sublinks", Input: "repeater", Children: destination, MaxRows: 8)]);
        var shared = new Field("navigation", "Shared links", "Navigation", "reference", TargetType: "navigation");
        cms.Page("standard", "Content page", [..link.Fields, links, shared,
            new("image", "Image", "Media", "media", Hint: "Shown as a wide header. Set the focus point in Media.")]);
        cms.ImageCrop("header", "Page header", 3, 1);
        cms.Page("fixture", "Fixture", [
            new("opponent", "Opponent", "Match", Required: true),
            new("date", "Match date", "Match", "date", true),
            new("kickoff", "Kickoff time", "Match", "time"),
            new("stadium", "Stadium name", "Venue", Required: true),
            new("parking", "Parking instructions", "Venue", "textarea"),
            new("admission", "Admission", "Tickets"),
            new("sale", "Ticket information", "Tickets", "textarea"),
            new("ticketStatus", "Availability", "Tickets", "choice",
                Options: [new("available", "On sale"), new("sold-out", "Sold out")]),
            new("remaining", "Tickets remaining", "Tickets", "integer", Minimum: 0),
            new("price", "Starting price", "Tickets", "decimal", Minimum: 0, Scale: 2,
                Hint: "Use up to two decimal places."),
            ..link.Fields,
            links, shared,
            new("searchTitle", "Search title", "SEO")]);
        cms.AddSharedNotice();
        cms.Content("navigation", "Shared links", links with { Required = true });
        cms.AllowChildren("navigation");

        cms.Position("before", "Above content");
        cms.Position("beside", "Beside content");
        cms.Position("after", "Below content");
        const string views = "/Pages/Shared/";
        cms.Widget("text", "Text", views + "_TextWidget.cshtml", [
            new("heading", "Heading", "Text"),
            new("body", "Body", "Text", "richtext", Required: true),
            ..link.Fields, links, shared
        ]);
        cms.AddQuotation();
        cms.AddFaq();
        cms.Section("panel", "Content panel", views + "_Panel.cshtml", ["text", "quote", "notice", "faq"]);
        cms.Section("cards", "Card grid", views + "_Cards.cshtml", ["text", "quote"], maximum: 4);
        cms.Section("announcement", "Announcement strip", views + "_Announcement.cshtml", ["text", "notice"], maximum: 1);

        // Blocks editors can stack in the page body. Each is an ordinary widget, so sections can share them.
        cms.AllowBlocks("standard", "text", "quote", "faq", "notice");
        cms.AllowBlocks("fixture", "text", "quote", "notice");
    }

    private static WidgetInstance Text(string heading, string body) =>
        new(Guid.NewGuid(), "text", 1, new Dictionary<string, string> { ["heading"] = heading, ["body"] = $"<p>{body}</p>" });

    public static IReadOnlyList<SeedPage> SeedPages => [
        new("/", "standard", new(
            new Dictionary<string, string> { ["title"] = "Home" },
            [Text("Welcome to Portside", "Follow the team from the waterfront. Check Fixtures for our next match.")],
            "custom", "Season passes are now available at the club office.")),
        new("/fixtures", "fixture", new(
            new Dictionary<string, string>
            {
                ["title"] = "Fixtures", ["opponent"] = "Bay City SC", ["stadium"] = "Harbor Park",
                ["date"] = "2027-03-13", ["kickoff"] = "15:00", ["admission"] = "$18 adults · $8 children",
                ["parking"] = "Use the north lot off Pier Street.", ["sale"] = "Box office opens at noon.",
                ["description"] = "Plan your next match day at Harbor Park."
            },
            [Text("Getting here", "The stadium is a short walk from the ferry terminal.")]), "/"),
        new("/fixtures/visiting", "standard", new(
            new Dictionary<string, string> { ["title"] = "Visiting supporters" },
            [Text("Away section", "Enter at Gate B. Accessible seating is available at the front of the stand.")]),
            "/fixtures"),
        new("/players", "roster", new(new Dictionary<string, string> { ["title"] = "Players" }, []), "/"),
        new("/club-room", "standard", new(
            new Dictionary<string, string> { ["title"] = "Club room" },
            [Text("Members only", "Season notices and volunteer rotas for signed-in members.")],
            Access: new([])), "/"),
        new("/club-room/coaches", "standard", new(
            new Dictionary<string, string> { ["title"] = "Coaching notes" },
            [Text("Coaches only", "Session plans shared between coaches. Open Team Planner from the member hub.")],
            Access: new(["coaches"])), "/club-room")
    ];
}
