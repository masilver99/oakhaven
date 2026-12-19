using Oakhaven.Core;

namespace Oakhaven.Web;

internal static class Portside
{
    public static void Register(PageDefinitionsBuilder cms)
    {
        cms.Page("standard", "Content page");
        cms.Page("fixture", "Fixture",
            new("opponent", "Opponent", "Match", Required: true),
            new("date", "Match date", "Match", "date", true),
            new("kickoff", "Kickoff time", "Match", "time"),
            new("stadium", "Stadium name", "Venue", Required: true),
            new("parking", "Parking instructions", "Venue", "textarea"),
            new("admission", "Admission", "Tickets"),
            new("sale", "Ticket information", "Tickets", "textarea"),
            new("searchTitle", "Search title", "SEO"));
    }

    public static IReadOnlyList<SeedPage> SeedPages => [
        new("/", "standard", new(
            new Dictionary<string, string> { ["title"] = "Home" },
            [new("Welcome to Portside", "Follow the team from the waterfront. Check Fixtures for our next match.")],
            "custom", "Season passes are now available at the club office.")),
        new("/fixtures", "fixture", new(
            new Dictionary<string, string>
            {
                ["title"] = "Fixtures", ["opponent"] = "Bay City SC", ["stadium"] = "Harbor Park",
                ["date"] = "2027-03-13", ["kickoff"] = "15:00", ["admission"] = "$18 adults · $8 children",
                ["parking"] = "Use the north lot off Pier Street.", ["sale"] = "Box office opens at noon.",
                ["description"] = "Plan your next match day at Harbor Park."
            },
            [new("Getting here", "The stadium is a short walk from the ferry terminal.")]), "/"),
        new("/fixtures/visiting", "standard", new(
            new Dictionary<string, string> { ["title"] = "Visiting supporters" },
            [new("Away section", "Enter at Gate B. Accessible seating is available at the front of the stand.")]),
            "/fixtures")
    ];
}
