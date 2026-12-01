using Catalog.Api.Data;
using Catalog.Api.MultiTenancy;
using Catalog.Api.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Catalog.Api.Services;

/// <summary>
/// Expira lojas de teste abandonadas (cadastro automático, Plan = "teste"):
/// - dono nunca entrou no painel (LastAccessAt nulo) após Signup:AbandonAfterDays (7) → loja
///   desativada (o mesmo bloqueio de sempre: cardápio 403, pedidos recusados) e AbandonedAt;
/// - após Signup:PurgeFilesAfterDays (30) desativada → apaga os arquivos enviados da loja
///   (logo/ícone/banner/capa, fotos dos produtos e as pastas uploads/stores/{slug} e
///   uploads/stores/{id da plataforma}) e limpa as referências. Os registros ficam.
/// - o mesmo vale para a loja excluída pelo painel da plataforma (DeletedAt), de qualquer plano.
/// Reativar = "Desbloquear loja" em /admin/lojas → Cobrança.
/// </summary>
public sealed class StoreCleanupService(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    IWebHostEnvironment environment,
    IMemoryCache cache,
    ILogger<StoreCleanupService> logger,
    PlatformAuditService? audit = null)
{
    public sealed record Result(int Abandoned, int Purged);

    public async Task<Result> RunAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        // Desligada por padrão: em produção a expiração é ligada de propósito (Signup:CleanupEnabled).
        if (!configuration.GetValue("Signup:CleanupEnabled", false)) return new Result(0, 0);
        var protectedIds = BillingOptions.ProtectedStores(configuration);
        var abandonAfterDays = configuration.GetValue("Signup:AbandonAfterDays", 7);
        var purgeAfterDays = configuration.GetValue("Signup:PurgeFilesAfterDays", 30);

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetService<CatalogDbContext>();
        if (db is null) return new Result(0, 0); // modo JSON: sem cadastro automático

        var abandoned = 0;
        if (abandonAfterDays > 0)
        {
            var limit = nowUtc.AddDays(-abandonAfterDays);
            var stale = await db.PlatformStores
                .Where(p => (p.Plan == "teste" || p.Plan == PlanCatalog.Starter) && p.Active && p.AbandonedAt == null
                    && p.LastAccessAt == null && p.CreatedAt <= limit)
                .ToListAsync(ct);
            stale.RemoveAll(p => p.StoreId is int sid && protectedIds.Contains(sid));
            foreach (var p in stale)
            {
                p.Active = false;
                p.Status = "inactive";
                p.AbandonedAt = nowUtc;
                p.UpdatedAt = nowUtc;
                logger.LogInformation("Loja de teste {Name} (StoreId {StoreId}) desativada por abandono.", p.Name, p.StoreId);
            }
            abandoned = stale.Count;
            if (abandoned > 0) await db.SaveChangesAsync(ct);
            if (audit is not null)
                foreach (var p in stale)
                    await audit.LogAsync(PlatformAuditService.SystemActor, "store.abandoned", p.Id, p.StoreId, new { abandonAfterDays }, ct);
        }

        var purged = 0;
        if (purgeAfterDays > 0)
        {
            var limit = nowUtc.AddDays(-purgeAfterDays);
            var toPurge = await db.PlatformStores
                .Where(p => !p.Active && p.FilesPurgedAt == null && p.StoreId != null
                    && (((p.Plan == "teste" || p.Plan == PlanCatalog.Starter) && p.AbandonedAt != null && p.AbandonedAt <= limit)
                        || (p.DeletedAt != null && p.DeletedAt <= limit)))
                .ToListAsync(ct);
            var uploadsRoot = StoreProvisioningService.ResolveUploadsRoot(configuration, environment.ContentRootPath);
            toPurge.RemoveAll(p => p.StoreId is int sid && protectedIds.Contains(sid));
            foreach (var p in toPurge)
            {
                try
                {
                    await PurgeStoreFilesAsync(p.StoreId!.Value, p.Id, uploadsRoot, ct);
                    p.LogoUrl = null;
                    p.FilesPurgedAt = nowUtc;
                    p.UpdatedAt = nowUtc;
                    purged++;
                    if (audit is not null)
                        await audit.LogAsync(PlatformAuditService.SystemActor, "store.files-purged", p.Id, p.StoreId, null, ct);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Falha ao apagar arquivos da loja {StoreId} (abandonada/excluída).", p.StoreId);
                }
            }
            if (purged > 0) await db.SaveChangesAsync(ct);
        }

        if (abandoned > 0 || purged > 0) cache.Remove(CatalogCacheKeys.PlatformStores);
        return new Result(abandoned, purged);
    }

    /// <summary>Apaga os arquivos da loja num escopo com o tenant definido (stores/products têm RLS).</summary>
    private async Task PurgeStoreFilesAsync(int storeId, Guid platformId, string uploadsRoot, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetStoreId(storeId);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

        var store = await db.Stores.FirstOrDefaultAsync(s => s.Id == storeId, ct);
        if (store is null) return;

        foreach (var url in new[] { store.LogoUrl, store.IconUrl, store.BannerUrl, store.CoverUrl })
        {
            ImageStorage.TryDeleteUpload(url, uploadsRoot);
            StoreUploads.TryDeleteLegacyRootFile(url, uploadsRoot); // logo-/icon- antigos direto em /uploads
        }
        store.LogoUrl = null;
        store.IconUrl = null;
        store.BannerUrl = null;
        store.CoverUrl = null;

        // Pastas próprias da loja: uploads/stores/{slug} (painel, cadastro e fotos dos produtos)
        // e uploads/stores/{id da plataforma} (logo e galeria do painel da plataforma).
        StoreUploads.DeleteStoreFolders(uploadsRoot, store.Slug, platformId);

        // Fotos dos produtos (inclui as antigas, gravadas na pasta compartilhada uploads/products).
        var products = await db.Products.Where(x => x.StoreId == storeId && x.ImageUrl != null).ToListAsync(ct);
        foreach (var product in products)
        {
            ImageStorage.TryDeleteUpload(product.ImageUrl, uploadsRoot);
            product.ImageUrl = null;
        }
        await db.SaveChangesAsync(ct);
    }
}
