namespace Catalog.Api.Platform.Media;

/// <summary>Arquivos das lojas da plataforma (logo e galeria). Abstrai o disco para os casos de uso.</summary>
public interface IStoreMediaStorage
{
    /// <summary>Grava o arquivo e devolve a URL pública (/uploads/stores/{id}/{prefixo}-{guid}{ext}).</summary>
    Task<string> SaveAsync(Guid storeId, string prefix, IFormFile file, string extension, CancellationToken ct = default);
    /// <summary>Apaga um arquivo enviado (ignora URLs fora de /uploads).</summary>
    void TryDelete(string? url);
}

/// <summary>Armazenamento local em Data:UploadsRoot (o mesmo servido em /uploads).</summary>
public sealed class LocalStoreMediaStorage(string uploadsRoot) : IStoreMediaStorage
{
    public async Task<string> SaveAsync(Guid storeId, string prefix, IFormFile file, string extension, CancellationToken ct = default)
    {
        var folder = storeId.ToString("N");
        var storeDir = Path.Combine(uploadsRoot, "stores", folder);
        Directory.CreateDirectory(storeDir);
        var fileName = $"{prefix}-{Guid.NewGuid():N}{extension}";
        await using (var fs = File.Create(Path.Combine(storeDir, fileName)))
        {
            await file.CopyToAsync(fs, ct);
        }
        return $"/uploads/stores/{folder}/{fileName}";
    }

    public void TryDelete(string? url)
    {
        if (!string.IsNullOrWhiteSpace(url)) ImageStorage.TryDeleteUpload(url, uploadsRoot);
    }
}
