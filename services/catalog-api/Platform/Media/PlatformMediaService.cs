using Catalog.Api.Models;
using Catalog.Api.Repositories;

namespace Catalog.Api.Platform.Media;

/// <summary>Logo e galeria das lojas: valida o arquivo, grava no armazenamento e atualiza o cadastro.</summary>
public interface IPlatformMediaService
{
    Task<ServiceResult<object>> SetLogoAsync(Guid storeId, IFormFile? file, CancellationToken ct = default);
    Task<ServiceResult<object>> AddGalleryImageAsync(Guid storeId, IFormFile? file, string? title, string? type, CancellationToken ct = default);
    Task<ServiceResult<PlatformStoreDto>> RemoveGalleryImageAsync(Guid storeId, string imageId, CancellationToken ct = default);
}

public sealed class PlatformMediaService(
    IPlatformStoreReader reader,
    IPlatformStoreWriter writer,
    IStoreMediaStorage storage,
    TimeProvider clock) : IPlatformMediaService
{
    public const int MaxTitleLength = 120;
    private static readonly string[] GalleryTypes = ["photo", "logo", "banner"];

    public async Task<ServiceResult<object>> SetLogoAsync(Guid storeId, IFormFile? file, CancellationToken ct = default)
    {
        if (ValidateFile(file, out var ext) is { } err) return ServiceResult<object>.Invalid(err);
        var existing = await reader.GetAsync(storeId, ct);
        if (existing is null) return ServiceResult<object>.NotFound(ServiceResultHttp.StoreNotFound);

        // Só apaga o logo anterior se ele for um arquivo da própria plataforma (uploads/stores/{id}).
        // O registro costuma apontar para o mesmo arquivo do logo da loja (cadastro e sincronização
        // com o painel do lojista): apagá-lo deixaria o cardápio sem logo.
        if (IsPlatformOwnedFile(existing.LogoUrl, storeId)) storage.TryDelete(existing.LogoUrl);
        var logoUrl = await storage.SaveAsync(storeId, "logo", file!, ext, ct);
        var updated = await writer.SetLogoAsync(storeId, logoUrl, ct);
        return updated is null
            ? ServiceResult<object>.NotFound(ServiceResultHttp.StoreNotFound)
            : ServiceResult<object>.Ok(new { logoUrl, store = updated });
    }

    public async Task<ServiceResult<object>> AddGalleryImageAsync(Guid storeId, IFormFile? file, string? title, string? type, CancellationToken ct = default)
    {
        if (ValidateFile(file, out var ext) is { } err) return ServiceResult<object>.Invalid(err);
        if (await reader.GetAsync(storeId, ct) is null) return ServiceResult<object>.NotFound(ServiceResultHttp.StoreNotFound);

        var cleanTitle = (title ?? "").Trim();
        if (cleanTitle.Length > MaxTitleLength) return ServiceResult<object>.Invalid("Título muito longo.");
        var cleanType = (type ?? "").Trim();
        if (!GalleryTypes.Contains(cleanType)) cleanType = "photo";

        var url = await storage.SaveAsync(storeId, "gallery", file!, ext, ct);
        var image = new GalleryImageDto(Guid.NewGuid().ToString("N"), cleanTitle, cleanType, url, clock.GetUtcNow().UtcDateTime);
        var updated = await writer.AddGalleryImageAsync(storeId, image, ct);
        return updated is null
            ? ServiceResult<object>.NotFound(ServiceResultHttp.StoreNotFound)
            : ServiceResult<object>.Ok(new { image, store = updated });
    }

    public async Task<ServiceResult<PlatformStoreDto>> RemoveGalleryImageAsync(Guid storeId, string imageId, CancellationToken ct = default)
    {
        var existing = await reader.GetAsync(storeId, ct);
        if (existing is null) return ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound);
        var target = (existing.Gallery ?? []).FirstOrDefault(g => g.Id == imageId);
        var updated = await writer.RemoveGalleryImageAsync(storeId, imageId, ct);
        if (target is not null) storage.TryDelete(target.Url);
        return updated is null
            ? ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound)
            : ServiceResult<PlatformStoreDto>.Ok(updated);
    }

    /// <summary>Arquivo gravado pelo painel da plataforma para este registro (uploads/stores/{id}/…).</summary>
    public static bool IsPlatformOwnedFile(string? url, Guid platformStoreId) =>
        !string.IsNullOrWhiteSpace(url)
        && !url.Contains("..", StringComparison.Ordinal)
        && url.Trim().StartsWith($"/uploads/stores/{platformStoreId:N}/", StringComparison.OrdinalIgnoreCase);

    private static string? ValidateFile(IFormFile? file, out string extension)
    {
        extension = "";
        if (file is null) return "Arquivo 'file' obrigatório.";
        return CatalogInputValidation.ValidateUpload(file, out extension);
    }
}
