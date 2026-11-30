using Catalog.Api.Models;
using Catalog.Api.MultiTenancy;
using Catalog.Api.Repositories;
using Catalog.Api.Services;

namespace Catalog.Api.Platform.Stores;

/// <summary>Visual do cardápio de uma loja visto pela plataforma (modelo de card + cores para a prévia).</summary>
public sealed record StoreAppearanceDto(
    string TipoCard,
    string? LayoutCardapio,
    string? EstiloBotao,
    string? CorPrimaria,
    string? CorSecundaria,
    string? CorFundo,
    string? CorTexto,
    bool Editable,
    /// <summary>Exibição dos produtos (vertical | horizontal), já com o padrão da loja aplicado.</summary>
    string MenuLayout = "vertical",
    /// <summary>true quando a loja escolheu a exibição; false quando usa o padrão.</summary>
    bool MenuLayoutCustom = false);

public sealed class UpdateStoreAppearanceRequest
{
    public string? TipoCard { get; set; }
    /// <summary>"vertical" | "horizontal" | "" (padrão). Pode ser alterado também nas lojas protegidas.</summary>
    public string? MenuLayout { get; set; }
}

/// <summary>Aparência do cardápio da loja pela plataforma (hoje: modelo de card dos produtos).</summary>
public interface IStoreAppearanceService
{
    Task<ServiceResult<StoreAppearanceDto>> GetAsync(Guid platformStoreId, CancellationToken ct = default);
    Task<ServiceResult<StoreAppearanceDto>> UpdateAsync(Guid platformStoreId, UpdateStoreAppearanceRequest request, CancellationToken ct = default);
}

/// <summary>
/// Lê e grava pelo mesmo repositório do painel do lojista, no contexto da loja (RLS/tenant),
/// então validação, cache do cardápio e resolução por slug seguem as mesmas regras.
/// Lojas protegidas (Platform:ProtectedStoreIds, a Fabin) mantêm o visual original.
/// </summary>
public sealed class StoreAppearanceService(
    IPlatformStoreReader stores,
    IServiceScopeFactory scopes,
    BillingOptions options) : IStoreAppearanceService
{
    public const string NoTenant = "Esta loja não tem cardápio vinculado.";
    public const string ProtectedStore = "Esta loja mantém o visual original e não pode ter o card alterado pela plataforma.";

    public async Task<ServiceResult<StoreAppearanceDto>> GetAsync(Guid platformStoreId, CancellationToken ct = default)
    {
        var target = await ResolveAsync(platformStoreId, ct);
        if (!target.Succeeded) return target.As<StoreAppearanceDto>();
        var storeId = target.Value;
        using var scope = TenantScope(storeId);
        var store = await scope.ServiceProvider.GetRequiredService<ICatalogRepository>().GetStoreAsync(ct);
        return ServiceResult<StoreAppearanceDto>.Ok(Map(store, Editable(storeId), storeId));
    }

    public async Task<ServiceResult<StoreAppearanceDto>> UpdateAsync(Guid platformStoreId, UpdateStoreAppearanceRequest request, CancellationToken ct = default)
    {
        var tipoCard = request.TipoCard?.Trim();
        var menuLayout = request.MenuLayout?.Trim();
        if (tipoCard is null && menuLayout is null)
            return ServiceResult<StoreAppearanceDto>.Invalid("Informe o modelo de card ou a exibição dos produtos.");
        if (tipoCard is not null && !CatalogInputValidation.CardTypes.Contains(tipoCard))
            return ServiceResult<StoreAppearanceDto>.Invalid("Modelo de card inválido.");
        if (menuLayout is not null && !CatalogInputValidation.MenuLayouts.Contains(menuLayout))
            return ServiceResult<StoreAppearanceDto>.Invalid("Exibição dos produtos inválida (vertical ou horizontal).");

        var target = await ResolveAsync(platformStoreId, ct);
        if (!target.Succeeded) return target.As<StoreAppearanceDto>();
        var storeId = target.Value;
        // O card das lojas protegidas (Fabin) não muda; a exibição (vertical/horizontal) pode mudar.
        if (tipoCard is not null && !Editable(storeId)) return ServiceResult<StoreAppearanceDto>.Conflict(ProtectedStore);

        using var scope = TenantScope(storeId);
        var catalog = scope.ServiceProvider.GetRequiredService<ICatalogRepository>();
        await catalog.UpdateStoreAsync(new PatchStoreRequest { TipoCard = tipoCard, MenuLayout = menuLayout }, ct);
        var store = await catalog.GetStoreAsync(ct);
        // A página pública (/{slug}) também guarda a loja resolvida em cache.
        scope.ServiceProvider.GetService<TenantResolverService>()?.Invalidate(store.Slug);
        return ServiceResult<StoreAppearanceDto>.Ok(Map(store, Editable(storeId), storeId));
    }

    private async Task<ServiceResult<int>> ResolveAsync(Guid platformStoreId, CancellationToken ct)
    {
        var platform = await stores.GetAsync(platformStoreId, ct);
        if (platform is null) return ServiceResult<int>.NotFound(ServiceResultHttp.StoreNotFound);
        return platform.StoreId is int id && id > 0 ? ServiceResult<int>.Ok(id) : ServiceResult<int>.Invalid(NoTenant);
    }

    private bool Editable(int storeId) => !options.Protected.Contains(storeId);

    private IServiceScope TenantScope(int storeId)
    {
        var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetStoreId(storeId);
        return scope;
    }

    private static StoreAppearanceDto Map(StoreDto s, bool editable, int storeId) => new(
        string.IsNullOrWhiteSpace(s.TipoCard) ? "foto-grande" : s.TipoCard!,
        s.LayoutCardapio, s.EstiloBotao, s.CorPrimaria, s.CorSecundaria, s.CorFundo, s.CorTexto, editable,
        CatalogInputValidation.EffectiveMenuLayout(s.MenuLayout, storeId),
        s.MenuLayout is "vertical" or "horizontal");
}
