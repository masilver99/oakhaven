using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Oakhaven.Authoring;
using Oakhaven.Core;
using Oakhaven.Delivery;

namespace Oakhaven.Persistence.EntityFrameworkCore;

public static class EntityFrameworkRegistration
{
    public static IServiceCollection AddOakhavenEntityFramework(
        this IServiceCollection services, string provider, Action<DbContextOptionsBuilder, ModuleMigrations?> configure)
    {
        services.AddDbContext<SiteDb>(options => configure(options, null));
        services.AddSingleton(new ModuleDatabase(provider, (options, module) => configure(options, module)));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<StaffActor>();
        services.AddScoped<IStaffSecurity, StaffSecurity>();
        services.AddScoped<IStaffDirectory, StaffDirectory>();
        services.AddScoped<IMemberEnrollment, MemberEnrollment>();
        services.AddScoped<IMemberDirectory, MemberDirectory>();
        services.AddScoped<IAccountDirectory<StaffAccount>, AccountDirectory<StaffAccount>>();
        services.AddScoped<IAccountDirectory<MemberAccount>, AccountDirectory<MemberAccount>>();
        services.AddScoped<IMediaLibrary, MediaLibrary>();
        services.AddScoped<IRecordStore, RecordStore>();
        services.AddScoped<IPublishedRecords, RecordStore>();
        services.AddScoped<ISettingsStore, SettingsStore>();
        services.AddScoped<IAuthoringStore, AuthoringStore>();
        services.AddScoped<IRedirectStore, RedirectStore>();
        services.AddScoped<IPublishedPageStore, PublishedPageStore>();
        services.AddScoped<IPublishedContent, PublishedPageStore>();
        services.AddScoped<ISiteInitializer, SiteInitializer>();
        services.AddScoped<SiteBackup>();
        return services;
    }
}
