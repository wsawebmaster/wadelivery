using Catalog.Api.Data;
using Catalog.Api.MultiTenancy;
using Catalog.Api.Repositories;
using Catalog.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Catalog.Api.Platform.Stores;

/// <summary>Confirmação da exclusão definitiva: o nome exato da loja.</summary>
public sealed record PurgeStoreRequest(string? ConfirmName);

/// <summary>O que foi apagado (vai também para o histórico da plataforma).</summary>
public sealed record StorePurgeResult(string Name, int? StoreId, string? Slug, int Orders, int Products, int Users, int Files);

/// <summary>Exclusão definitiva de uma loja (dados, arquivos e registro da plataforma).</summary>
public interface IStorePurgeService
{
    Task<ServiceResult<StorePurgeResult>> PurgeAsync(Guid platformStoreId, string? confirmName, CancellationToken ct = default);
}

/// <summary>
/// Apaga de vez uma loja já excluída/desativada: pedidos, mesas, cardápio, usuários e sessões,
/// links de confirmação, a loja (o slug fica livre) e o registro da plataforma, tudo numa
/// transação; depois apaga os arquivos enviados. Regras: só com PostgreSQL, só loja inativa,
/// nunca uma loja protegida (Platform:ProtectedStoreIds, Fabin) e com o nome digitado.
/// O histórico (platform_audit) é mantido, com o registro "store.purge".
/// </summary>
public sealed class StorePurgeService(
    IServiceScopeFactory scopes,
    IConfiguration config,
    IHostEnvironment env,
    IMemoryCache cache,
    CatalogCacheInvalidator invalidator,
    ILogger<StorePurgeService> logger) : IStorePurgeService
{
    public async Task<ServiceResult<StorePurgeResult>> PurgeAsync(Guid platformStoreId, string? confirmName, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetService<CatalogDbContext>();
        if (db is null)
            return ServiceResult<StorePurgeResult>.Conflict("A exclusão definitiva só está disponível com PostgreSQL.");

        var platform = await db.PlatformStores.AsNoTracking().FirstOrDefaultAsync(p => p.Id == platformStoreId, ct);
        if (platform is null) return ServiceResult<StorePurgeResult>.NotFound(ServiceResultHttp.StoreNotFound);

        var protectedIds = BillingOptions.ProtectedStores(config);
        if (platform.StoreId is int protectedId && (protectedId == PlatformStoreService.RunningStoreId || protectedIds.Contains(protectedId)))
            return ServiceResult<StorePurgeResult>.Conflict("Esta loja é protegida e não pode ser excluída.");
        if (platform.Active)
            return ServiceResult<StorePurgeResult>.Conflict("Exclua (desative) a loja antes de apagá-la definitivamente.");
        if (!string.Equals((confirmName ?? "").Trim(), (platform.Name ?? "").Trim(), StringComparison.Ordinal))
            return ServiceResult<StorePurgeResult>.Invalid("Digite o nome exato da loja para confirmar.");

        var files = new List<string?> { platform.LogoUrl };
        string? slug = null;
        int orders = 0, products = 0, users = 0;

        if (platform.StoreId is int storeId)
        {
            // stores/products/categories/ingredients/orders/store_tables têm RLS: a exclusão roda
            // com a própria loja no contexto (o TenantRlsInterceptor define app.current_store_id).
            using var tenantScope = scopes.CreateScope();
            tenantScope.ServiceProvider.GetRequiredService<TenantContext>().SetStoreId(storeId);
            var tdb = tenantScope.ServiceProvider.GetRequiredService<CatalogDbContext>();

            await using var tx = await tdb.Database.BeginTransactionAsync(ct);
            var store = await tdb.Stores.AsNoTracking().FirstOrDefaultAsync(s => s.Id == storeId, ct);
            slug = store?.Slug;
            if (store is not null) files.AddRange([store.LogoUrl, store.IconUrl, store.BannerUrl, store.CoverUrl]);
            files.AddRange(await tdb.Products.AsNoTracking().Where(p => p.StoreId == storeId && p.ImageUrl != null).Select(p => p.ImageUrl).ToListAsync(ct));

            if (await TableExistsAsync(tdb, "orders", ct))
                orders = await tdb.Database.ExecuteSqlRawAsync("""DELETE FROM orders WHERE "StoreId" = {0}""", [storeId], ct);
            if (await TableExistsAsync(tdb, "store_tables", ct))
                await tdb.Database.ExecuteSqlRawAsync("""DELETE FROM store_tables WHERE "StoreId" = {0}""", [storeId], ct);
            await tdb.Database.ExecuteSqlRawAsync(
                """DELETE FROM product_ingredients WHERE "ProductId" IN (SELECT "Id" FROM products WHERE "StoreId" = {0})""", [storeId], ct);
            products = await tdb.Database.ExecuteSqlRawAsync("""DELETE FROM products WHERE "StoreId" = {0}""", [storeId], ct);
            await tdb.Database.ExecuteSqlRawAsync("""DELETE FROM categories WHERE "StoreId" = {0}""", [storeId], ct);
            await tdb.Database.ExecuteSqlRawAsync("""DELETE FROM ingredients WHERE "StoreId" = {0}""", [storeId], ct);
            await tdb.Database.ExecuteSqlRawAsync("""DELETE FROM pin_sessions WHERE "StoreId" = {0}""", [storeId], ct);
            await tdb.Database.ExecuteSqlRawAsync(
                """DELETE FROM email_confirmation_tokens WHERE "StoreId" = {0} OR "AdminUserId" IN (SELECT "Id" FROM admin_users WHERE "StoreId" = {0})""", [storeId], ct);
            users = await tdb.Database.ExecuteSqlRawAsync("""DELETE FROM admin_users WHERE "StoreId" = {0}""", [storeId], ct);
            await tdb.Database.ExecuteSqlRawAsync("""DELETE FROM stores WHERE "Id" = {0}""", [storeId], ct);
            await tdb.Database.ExecuteSqlRawAsync("""DELETE FROM platform_stores WHERE "Id" = {0}""", [platformStoreId], ct);
            await tx.CommitAsync(ct);
        }
        else
        {
            await db.Database.ExecuteSqlRawAsync("""DELETE FROM platform_stores WHERE "Id" = {0}""", [platformStoreId], ct);
        }

        // Arquivos: só depois do commit (se a transação falhar, nada some do disco).
        var removedFiles = DeleteFiles(files, slug, platformStoreId);

        if (platform.StoreId is int sid) invalidator.InvalidateStore(sid);
        invalidator.InvalidateSlug(slug);
        invalidator.InvalidateGlobal();
        scope.ServiceProvider.GetService<TenantResolverService>()?.Invalidate(slug);
        cache.Remove(CatalogCacheKeys.PlatformStores);

        logger.LogInformation("Loja {Name} (StoreId {StoreId}, slug {Slug}) excluída definitivamente: {Orders} pedidos, {Products} produtos, {Users} usuários.",
            platform.Name, platform.StoreId, slug, orders, products, users);
        return ServiceResult<StorePurgeResult>.Ok(new StorePurgeResult(platform.Name ?? "", platform.StoreId, slug, orders, products, users, removedFiles));
    }

    private int DeleteFiles(IEnumerable<string?> urls, string? slug, Guid platformStoreId)
    {
        var uploadsRoot = UploadsPath.Resolve(config, env);
        var removed = StoreUploads.DeleteStoreFolders(uploadsRoot, slug, platformStoreId);
        foreach (var url in urls.Where(u => !string.IsNullOrWhiteSpace(u)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            // Arquivos antigos fora da pasta da loja (uploads/products e logo-/icon- da raiz).
            ImageStorage.TryDeleteUpload(url, uploadsRoot);
            if (StoreUploads.TryDeleteLegacyRootFile(url, uploadsRoot)) removed++;
        }
        return removed;
    }

    private static async Task<bool> TableExistsAsync(CatalogDbContext db, string table, CancellationToken ct) =>
        await db.Database
            .SqlQueryRaw<bool>("""SELECT to_regclass({0}) IS NOT NULL AS "Value" """, $"public.{table}")
            .SingleAsync(ct);
}
