namespace Oakhaven;

public record Field(string Key, string Label, string Group, string Input = "text", bool Required = false);
public record Definition(string Key, string Label, params Field[] Extra)
{
    public IEnumerable<Field> Fields => Definitions.Common.Concat(Extra);
}

public static class Definitions
{
    public static readonly Field[] Common = [
        new("title", "Page title", "General", Required:true),
        new("description", "Meta description", "SEO", "textarea")
    ];
    public static readonly Definition[] Pages = [
        new("standard", "Content page"),
        new("fixture", "Fixture",
            new("opponent", "Opponent", "Match", Required:true),
            new("date", "Match date", "Match", "date", true),
            new("kickoff", "Kickoff time", "Match", "time"),
            new("stadium", "Stadium name", "Venue", Required:true),
            new("parking", "Parking instructions", "Venue", "textarea"),
            new("admission", "Admission", "Tickets"),
            new("sale", "Ticket information", "Tickets", "textarea"),
            new("searchTitle", "Search title", "SEO"))
    ];
    public static Definition Get(string key) => Pages.Single(t => t.Key == key);
}

public record TextBlock(string Heading, string Body);
public record Document(Dictionary<string,string> Fields, List<TextBlock> Blocks, string BannerMode = "inherit", string Banner = "")
{
    public string Value(string key) => Fields.GetValueOrDefault(key, "");
    public string Title => Value("title");
}
public record SiteView(string Type, Document Content, string Banner, List<(string Path,string Title)> Links);
