using Catalog.Api.Platform.Billing;
using Catalog.Api.Platform.Media;
using Catalog.Api.Platform.Prospects;
using Catalog.Api.Platform.Stores;
using Catalog.Api.Repositories;
using Catalog.Api.Services;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Catalog.Api.Platform;

/// <summary>Pasta dos uploads (Data:UploadsRoot ou wwwroot/uploads), usada pelo app e pelos serviços.</summary>
public static class UploadsPath
{
    public static string Resolve(IConfiguration config, IHostEnvironment env)
    {
        var root = StoreProvisioningService.ResolveUploadsRoot(config, env.ContentRootPath);
        Directory.CreateDirectory(root);
        return root;
    }
}

/// <summary>
/// Registro do módulo da plataforma (composição num só lugar): casos de uso por interface,
/// interfaces estreitas do repositório, opções de cobrança e relógio injetáveis.
/// O repositório concreto (EF ou JSON) continua registrado como IPlatformStoreRepository.
/// </summary>
public static class PlatformModule
{
    public static IServiceCollection AddPlatformModule(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(sp => BillingOptions.FromConfig(sp.GetRequiredService<IConfiguration>()));
        services.TryAddSingleton<IPlatformAuditLog>(sp => sp.GetRequiredService<PlatformAuditService>());

        // Cada consumidor pede só a parte do repositório de que precisa (mesma instância).
        services.TryAddScoped<IPlatformStoreReader>(sp => sp.GetRequiredService<IPlatformStoreRepository>());
        services.TryAddScoped<IPlatformStoreWriter>(sp => sp.GetRequiredService<IPlatformStoreRepository>());
        services.TryAddScoped<IPlatformBillingRepository>(sp => sp.GetRequiredService<IPlatformStoreRepository>());
        services.TryAddScoped<IPlatformStoreActivityRepository>(sp => sp.GetRequiredService<IPlatformStoreRepository>());

        services.TryAddSingleton<IStoreMediaStorage>(sp =>
            new LocalStoreMediaStorage(UploadsPath.Resolve(sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<IHostEnvironment>())));

        services.TryAddScoped<IPlatformBillingService, PlatformBillingService>();
        services.TryAddScoped<IBillingDefaultsService, BillingDefaultsService>();
        services.TryAddScoped<Settings.ISiteSeasonalService, Settings.SiteSeasonalService>();
        services.TryAddScoped<IPlatformStoreService, PlatformStoreService>();
        services.TryAddScoped<IPlatformStoreUserService, PlatformStoreUserService>();
        services.TryAddScoped<IPlatformMediaService, PlatformMediaService>();
        services.TryAddScoped<IStoreAppearanceService, StoreAppearanceService>();
        services.TryAddScoped<IStorePurgeService, StorePurgeService>();
        services.TryAddSingleton<SupportAccessCodes>();
        services.TryAddScoped<ISupportAccessService, SupportAccessService>();
        services.TryAddScoped<IPlatformStoreChangeFeed, PlatformStoreChangeFeed>();
        services.TryAddSingleton<IPlaceSearch, OsmPlacesClient>();
        services.TryAddScoped<IProspectService, ProspectService>();
        return services;
    }
}
