using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Core;

namespace Oakhaven.AspNetCore;

// Modules are trusted application code, registered explicitly by the host.
public interface IOakhavenModule
{
    string Key { get; }
    Version Version { get; }
    IEnumerable<Type> RequiredServices => [];
    void Register(PageDefinitionsBuilder definitions, IServiceCollection services);
}
