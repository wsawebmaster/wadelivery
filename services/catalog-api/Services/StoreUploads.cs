using Serilog;

namespace Catalog.Api.Services;

/// <summary>
/// Arquivos enviados por loja: logo, ícone, banner e capa em <c>uploads/stores/{slug}/</c> e fotos
/// dos produtos em <c>uploads/stores/{slug}/products/</c>. Sem slug na requisição (fronts antigos
/// da Fabin, que não enviam X-Tenant-Slug) o lugar antigo é mantido (<c>/uploads</c> e
/// <c>/uploads/products</c>), o mesmo comportamento da versão em produção.
/// </summary>
public static class StoreUploads
{
    /// <summary>Pasta relativa da loja ("stores/{slug}") ou nulo quando o slug é inválido/ausente.</summary>
    public static string? StoreFolder(string? slug)
    {
        var clean = (slug ?? "").Trim().ToLowerInvariant();
        return clean.Length > 0 && CatalogInputValidation.IsValidTenantSlug(clean) ? $"stores/{clean}" : null;
    }

    /// <summary>Pasta relativa das fotos de produto ("stores/{slug}/products" ou o antigo "products").</summary>
    public static string ProductsFolder(string? slug) =>
        StoreFolder(slug) is { } folder ? $"{folder}/products" : "products";

    /// <summary>A URL aponta para um arquivo dentro da pasta desta loja?</summary>
    public static bool IsInStoreFolder(string? url, string? slug)
    {
        var folder = StoreFolder(slug);
        var value = (url ?? "").Trim();
        return folder is not null
            && !value.Contains("..", StringComparison.Ordinal)
            && value.StartsWith($"/uploads/{folder}/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Arquivo antigo de logo/ícone gravado direto em /uploads (antes das pastas por loja):
    /// "/uploads/logo-{guid}.ext" ou "/uploads/icon-{guid}.ext". Cada um foi criado pelo envio
    /// de uma única loja.
    /// </summary>
    public static bool IsLegacyRootStoreFile(string? url) =>
        System.Text.RegularExpressions.Regex.IsMatch(
            (url ?? "").Trim(),
            "^/uploads/(logo|icon)-[0-9a-f]{32}\\.[a-z0-9]{2,5}$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Grava o arquivo enviado na pasta da loja e devolve a URL pública.</summary>
    public static async Task<string> SaveAsync(IFormFile file, string uploadsRoot, string? slug, string prefix, string extension, CancellationToken ct)
    {
        var folder = StoreFolder(slug);
        var directory = folder is null ? uploadsRoot : Path.Combine(uploadsRoot, "stores", folder["stores/".Length..]);
        Directory.CreateDirectory(directory);
        var fileName = $"{prefix}-{Guid.NewGuid():N}{extension}";
        await using (var fs = File.Create(Path.Combine(directory, fileName)))
        {
            await file.CopyToAsync(fs, ct);
        }
        return folder is null ? $"/uploads/{fileName}" : $"/uploads/{folder}/{fileName}";
    }

    /// <summary>
    /// Apaga o arquivo que acabou de ser substituído, se for desta loja (pasta própria ou o
    /// logo/ícone antigo em /uploads) e não estiver mais em uso em outro campo. Sem slug não
    /// apaga nada (fronts antigos da Fabin: mesmo comportamento de antes).
    /// </summary>
    public static bool DeleteReplaced(string? oldUrl, string? newUrl, string? slug, string uploadsRoot, params string?[] stillInUse)
    {
        var old = (oldUrl ?? "").Trim();
        if (old.Length == 0 || StoreFolder(slug) is null) return false;
        if (string.Equals(old, (newUrl ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return false;
        if (stillInUse.Any(u => string.Equals((u ?? "").Trim(), old, StringComparison.OrdinalIgnoreCase))) return false;
        if (IsInStoreFolder(old, slug))
        {
            ImageStorage.TryDeleteUpload(old, uploadsRoot);
            return true;
        }
        return IsLegacyRootStoreFile(old) && TryDeleteLegacyRootFile(old, uploadsRoot);
    }

    /// <summary>
    /// Apaga um logo/ícone antigo gravado direto em /uploads (ImageStorage.TryDeleteUpload só
    /// apaga arquivos em subpastas). Só aceita o padrão logo-/icon-{guid}.
    /// </summary>
    public static bool TryDeleteLegacyRootFile(string? url, string uploadsRoot)
    {
        if (!IsLegacyRootStoreFile(url)) return false;
        var path = Path.Combine(uploadsRoot, Path.GetFileName(url!.Trim()));
        if (!File.Exists(path)) return false;
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Falha ao remover arquivo de imagem {Path}", path);
            return false;
        }
    }

    /// <summary>
    /// Apaga as pastas da loja: uploads/stores/{slug} (painel e cadastro) e
    /// uploads/stores/{id da plataforma} (logo e galeria enviados pelo painel da plataforma).
    /// Só apaga caminhos dentro de uploads/stores.
    /// </summary>
    public static int DeleteStoreFolders(string uploadsRoot, string? slug, Guid? platformId)
    {
        var storesRoot = Path.GetFullPath(Path.Combine(uploadsRoot, "stores")) + Path.DirectorySeparatorChar;
        var names = new List<string>();
        if (StoreFolder(slug) is { } folder) names.Add(folder["stores/".Length..]);
        if (platformId is Guid id && id != Guid.Empty) names.Add(id.ToString("N"));

        var removed = 0;
        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var dir = Path.GetFullPath(Path.Combine(storesRoot, name));
            if (!dir.StartsWith(storesRoot, StringComparison.Ordinal) || !Directory.Exists(dir)) continue;
            try
            {
                Directory.Delete(dir, recursive: true);
                removed++;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Falha ao apagar a pasta de uploads da loja {Dir}", dir);
            }
        }
        return removed;
    }
}
