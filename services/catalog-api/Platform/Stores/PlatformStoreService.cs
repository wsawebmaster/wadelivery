using Catalog.Api.Models;
using Catalog.Api.Repositories;
using Catalog.Api.Services;

namespace Catalog.Api.Platform.Stores;

/// <summary>Filtros opcionais da lista de lojas (querystring de GET /platform-stores).</summary>
public sealed record PlatformStoreQuery(string? Search, string? Status, string? City, string? Plan, string? Segment);

/// <summary>Resultado da troca de segmento (loja + o que foi aplicado no cardápio).</summary>
public sealed record SegmentChangeResult(PlatformStoreDto Store, object Applied);

/// <summary>Casos de uso do cadastro de lojas da plataforma.</summary>
public interface IPlatformStoreService
{
    Task<List<PlatformStoreDto>> ListAsync(PlatformStoreQuery query, CancellationToken ct = default);
    Task<ServiceResult<PlatformStoreDto>> GetAsync(Guid id, CancellationToken ct = default);
    Task<ServiceResult<CreatePlatformStoreResponse>> CreateAsync(UpsertPlatformStoreRequest request, CancellationToken ct = default);
    Task<ServiceResult<CreatePlatformStoreResponse>> DuplicateAsync(Guid id, UpsertPlatformStoreRequest? request, CancellationToken ct = default);
    Task<ServiceResult<PlatformStoreDto>> UpdateAsync(Guid id, UpsertPlatformStoreRequest request, CancellationToken ct = default);
    Task<ServiceResult<bool>> DeleteAsync(Guid id, CancellationToken ct = default);
    Task<ServiceResult<SegmentChangeResult>> ChangeSegmentAsync(Guid id, SetPlatformSegmentRequest request, CancellationToken ct = default);
}

public sealed class PlatformStoreService(
    IPlatformStoreReader reader,
    IPlatformStoreWriter writer,
    IAdminUserRepository users,
    SegmentApplier segmentApplier,
    TenantResolverService tenantResolver) : IPlatformStoreService
{
    /// <summary>Loja em execução (Fabin): nunca pode ser excluída pela plataforma.</summary>
    public const int RunningStoreId = 1;

    private static string Location(Guid id) => $"/api/v1/admin/platform-stores/{id}";

    public async Task<List<PlatformStoreDto>> ListAsync(PlatformStoreQuery query, CancellationToken ct = default) =>
        Filter(await reader.ListAsync(ct), query).ToList();

    /// <summary>Filtro em memória da lista (busca em vários campos + filtros exatos).</summary>
    public static IEnumerable<PlatformStoreDto> Filter(IEnumerable<PlatformStoreDto> stores, PlatformStoreQuery query)
    {
        static bool Has(string? value, string term) => value?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false;
        static bool Same(string? value, string? filter) => string.Equals(value, filter!.Trim(), StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var q = query.Search.Trim();
            stores = stores.Where(x => Has(x.Name, q) || Has(x.Cnpj, q) || Has(x.RazaoSocial, q)
                || Has(x.ContactName, q) || Has(x.City, q) || Has(x.Domain, q));
        }
        if (!string.IsNullOrWhiteSpace(query.Status)) stores = stores.Where(x => Same(x.Status, query.Status));
        if (!string.IsNullOrWhiteSpace(query.City)) stores = stores.Where(x => Same(x.City, query.City));
        if (!string.IsNullOrWhiteSpace(query.Plan)) stores = stores.Where(x => Same(x.Plan, query.Plan));
        if (!string.IsNullOrWhiteSpace(query.Segment)) stores = stores.Where(x => Same(x.Segment, query.Segment));
        return stores;
    }

    public async Task<ServiceResult<PlatformStoreDto>> GetAsync(Guid id, CancellationToken ct = default) =>
        await reader.GetAsync(id, ct) is { } store
            ? ServiceResult<PlatformStoreDto>.Ok(store)
            : ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound);

    public async Task<ServiceResult<CreatePlatformStoreResponse>> CreateAsync(UpsertPlatformStoreRequest request, CancellationToken ct = default)
    {
        if (CatalogInputValidation.ValidatePlatformStore(request) is { } err)
            return ServiceResult<CreatePlatformStoreResponse>.Invalid(err);
        var admin = await ResolveAdminAsync(request, ct);
        if (!admin.Succeeded) return admin.As<CreatePlatformStoreResponse>();

        var created = await writer.CreateAsync(request, ct);
        return await WithAdminAsync(created, admin.Value, ct);
    }

    public async Task<ServiceResult<CreatePlatformStoreResponse>> DuplicateAsync(Guid id, UpsertPlatformStoreRequest? request, CancellationToken ct = default)
    {
        var admin = await ResolveAdminAsync(request, ct);
        if (!admin.Succeeded) return admin.As<CreatePlatformStoreResponse>();

        PlatformStoreDto copy;
        try
        {
            copy = await writer.DuplicateAsync(id, ct);
        }
        catch (KeyNotFoundException)
        {
            return ServiceResult<CreatePlatformStoreResponse>.NotFound(ServiceResultHttp.StoreNotFound);
        }
        return await WithAdminAsync(copy, admin.Value, ct);
    }

    public async Task<ServiceResult<PlatformStoreDto>> UpdateAsync(Guid id, UpsertPlatformStoreRequest request, CancellationToken ct = default)
    {
        var stored = (await reader.GetAsync(id, ct))?.MonthlyFee;
        if (CatalogInputValidation.ValidatePlatformStore(request, stored) is { } err)
            return ServiceResult<PlatformStoreDto>.Invalid(err);
        return await writer.UpdateAsync(id, request, ct) is { } updated
            ? ServiceResult<PlatformStoreDto>.Ok(updated)
            : ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound);
    }

    public async Task<ServiceResult<bool>> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var existing = await reader.GetAsync(id, ct);
        if (existing is null) return ServiceResult<bool>.NotFound(ServiceResultHttp.StoreNotFound);
        if (existing.StoreId == RunningStoreId)
            return ServiceResult<bool>.Conflict("Esta é a loja em execução (Fabin Lanches) e não pode ser excluída.");
        return await writer.DeleteAsync(id, ct)
            ? ServiceResult<bool>.NoContent()
            : ServiceResult<bool>.NotFound(ServiceResultHttp.StoreNotFound);
    }

    /// <summary>
    /// Segmento (lanchonete, pizzaria…): ApplyPalette aplica as cores (e refaz o logo padrão nelas);
    /// ApplySamples troca os produtos de exemplo. Itens criados pelo lojista nunca são alterados.
    /// </summary>
    public async Task<ServiceResult<SegmentChangeResult>> ChangeSegmentAsync(Guid id, SetPlatformSegmentRequest request, CancellationToken ct = default)
    {
        var segment = Catalog.Api.Services.SegmentPalettes.Normalize(request.Segment);
        if (!SegmentPalettes.All.Any(p => p.Segment == segment))
            return ServiceResult<SegmentChangeResult>.Invalid("Segmento inválido.");

        var updated = await writer.SetSegmentAsync(id, segment, ct);
        if (updated is null) return ServiceResult<SegmentChangeResult>.NotFound(ServiceResultHttp.StoreNotFound);

        SegmentApplier.Result? applied = null;
        if (updated.StoreId is int storeId && storeId > 0)
        {
            applied = await segmentApplier.ApplyAsync(storeId, segment, request.ApplyPalette, request.ApplySamples, ct);
            // O registro da plataforma mostra o mesmo logo da loja.
            if (applied.NewLogoUrl is not null)
                updated = await writer.SetLogoAsync(id, applied.NewLogoUrl, ct) ?? updated;
            tenantResolver.Invalidate(applied.Slug);
        }
        return ServiceResult<SegmentChangeResult>.Ok(new SegmentChangeResult(updated, new
        {
            colors = applied?.ColorsApplied ?? false,
            logo = applied?.NewLogoUrl is not null,
            samplesRemoved = applied?.SamplesRemoved ?? 0,
            samplesAdded = applied?.SamplesAdded ?? 0,
        }));
    }

    private sealed record AdminCredentials(string Username, string Password);

    /// <summary>Usuário administrador opcional informado no cadastro/duplicação: valida e checa duplicidade.</summary>
    private async Task<ServiceResult<AdminCredentials?>> ResolveAdminAsync(UpsertPlatformStoreRequest? request, CancellationToken ct)
    {
        if (request is null || (string.IsNullOrWhiteSpace(request.AdminUsername) && string.IsNullOrWhiteSpace(request.AdminPassword)))
            return ServiceResult<AdminCredentials?>.Ok(null);

        var userErr = CatalogInputValidation.ValidateStoreUser(
            new CreateStoreUserRequest(request.AdminUsername ?? "", request.AdminPassword ?? "", "Admin"));
        if (userErr is not null) return ServiceResult<AdminCredentials?>.Invalid(userErr);
        var username = request.AdminUsername!.Trim();
        if (await users.UsernameExistsAsync(username, ct))
            return ServiceResult<AdminCredentials?>.Conflict("Este usuário já existe. Escolha outro nome de usuário.");
        return ServiceResult<AdminCredentials?>.Ok(new AdminCredentials(username, request.AdminPassword!));
    }

    private async Task<ServiceResult<CreatePlatformStoreResponse>> WithAdminAsync(PlatformStoreDto store, AdminCredentials? admin, CancellationToken ct)
    {
        if (admin is not null)
            await users.CreateAsync(new CreateStoreUserRequest(admin.Username, admin.Password, "Admin", store.StoreId), ct);
        return ServiceResult<CreatePlatformStoreResponse>.Created(
            new CreatePlatformStoreResponse(store, admin?.Username ?? "", admin?.Password, store.StoreId is not null),
            Location(store.Id));
    }
}
