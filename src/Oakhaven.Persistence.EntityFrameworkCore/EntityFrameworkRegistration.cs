using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Delivery;

namespace Oakhaven.Persistence.EntityFrameworkCore;

public static class EntityFrameworkRegistration
{
    public static IServiceCollection AddOakhavenEntityFramework(
        this IServiceCollection services, Action<DbContextOptionsBuilder> configure)
    {
        services.AddDbContext<SiteDb>(configure);
        services.AddScoped<IRecordStore, RecordStore>();
        services.AddScoped<IPublishedRecords, RecordStore>();
        services.AddScoped<ISettingsStore, SettingsStore>();
        services.AddScoped<IAuthoringStore, AuthoringStore>();
        services.AddScoped<IPublishedPageStore, PublishedPageStore>();
        services.AddScoped<IPublishedContent, PublishedPageStore>();
        services.AddScoped<ISiteInitializer, SiteInitializer>();
        return services;
    }
}
