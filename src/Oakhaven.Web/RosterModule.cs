using Oakhaven.AspNetCore;
using Oakhaven.Core;
using Oakhaven.Delivery;

namespace Oakhaven.Web;

public sealed record Player(string Name, string Position, string Biography, string Photo);

public sealed class RosterModule : IOakhavenModule
{
    public string Key => "portside.roster";
    public Version Version => new(1, 0);
    public IEnumerable<Type> RequiredServices => [typeof(PublishedCollection<Player>)];

    public void Register(PageDefinitionsBuilder cms, IServiceCollection services)
    {
        cms.Collection<Player>("players", "Players", [
            new("position", "Position", "Squad", Required: true),
            new("bio", "Biography", "Profile", "textarea"),
            new("photo", "Photo", "Profile", "media", Hint: "Shown as a square card. Set the focus point in Media.")
        ], record => new(record.Name, record.Value("position"), record.Value("bio"), record.Value("photo")));
        cms.ImageCrop("card", "Player card", 1, 1);
        cms.DynamicPage("roster", "Player directory", "players", "/Pages/Shared/_Website.cshtml");

        services.AddScoped(sp => sp.GetRequiredService<IPublishedCollections>().Open<Player>("players"));
    }
}
