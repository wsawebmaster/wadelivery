using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Catalog.Api.Platform.Backup;

/// <summary>Loja local que corresponde a uma loja do remoto (ou nenhuma: a loja será criada no local).</summary>
/// <param name="PlatformId">Registro local da plataforma (platform_stores.Id), se houver.</param>
/// <param name="StoreId">Loja local (stores.Id), se houver.</param>
/// <param name="By">Como foi ligada: "id" (mesmo registro), "slug" ou null (não existe no local).</param>
/// <param name="OwnBackend">A loja local tem um backend próprio (como a Fabin): cardápio e pedidos vêm dele.</param>
public sealed record BackupLocalMatch(Guid? PlatformId, int? StoreId, string? By, bool OwnBackend);

/// <summary>Linha resumida de uma loja (local ou remota) para casar as duas listas.</summary>
public sealed record BackupIndexRow(Guid Id, int? StoreId, string? Slug, string? BackUrl = null, bool HasBackCredentials = false);

/// <summary>Diferença entre local e remoto numa tabela da loja.</summary>
public sealed record BackupTableDiff(string Table, int Local, int Remote, int OnlyLocal, int OnlyRemote, int Changed);

/// <summary>Campo do registro da plataforma diferente entre local e remoto.</summary>
public sealed record BackupFieldDiff(string Field, string? Local, string? Remote);

/// <summary>
/// Regras puras do backup das lojas do remoto (botão "Ferramentas" de /admin/lojas): o que sai na
/// exportação, como casar as lojas, que arquivos de /uploads baixar e como comparar.
/// </summary>
public static class PlatformBackupRules
{
    public const int FormatVersion = 1;

    /// <summary>
    /// Colunas de platform_stores que pertencem à máquina (endereços e credenciais de conexão):
    /// nunca saem na exportação e, no backup, o local mantém as suas.
    /// </summary>
    public static readonly IReadOnlyList<string> MachineColumns =
    [
        "BackUrl", "BackNotes", "BackUsername", "BackPassword", "DatabaseInfo", "DatabaseUrl",
        "LocalFrontUrl", "LocalBackUrl", "LocalAdminUrl", "LocalDatabaseUrl", "ApiKey",
    ];

    /// <summary>Tabelas da loja copiadas no backup, na ordem de inserção. Usuários e sessões ficam de fora.</summary>
    public static readonly IReadOnlyList<string> StoreTables =
    [
        "categories", "ingredients", "products", "product_ingredients", "store_tables", "orders", "store_onboarding",
    ];

    /// <summary>Chave usada para comparar as linhas de cada tabela (o Id numérico muda entre bancos).</summary>
    public static string CompareKey(string table) => table switch
    {
        "orders" => "OrderId",
        "store_tables" => "AccessCode",
        "product_ingredients" => "ProductId+IngredientId",
        "store_onboarding" => "StoreId",
        _ => "Id",
    };

    /// <summary>Campos ignorados ao comparar linhas: mudam de um banco para o outro sem ser diferença real.</summary>
    public static IReadOnlySet<string> CompareIgnored(string table) => table switch
    {
        "orders" => new HashSet<string> { "Id", "StoreId", "TableId", "WaiterId", "CreatedByUserId" },
        "store_tables" => new HashSet<string> { "Id", "StoreId" },
        _ => new HashSet<string> { "StoreId" },
    };

    /// <summary>Campos do registro da plataforma que não entram na comparação.</summary>
    public static readonly IReadOnlySet<string> PlatformCompareIgnored =
        new HashSet<string>(MachineColumns.Concat(["Id", "StoreId", "StatsJson", "UpdatedAt"]), StringComparer.Ordinal);

    /// <summary>Raiz da API (sem "/api/v1" nem barra final), em minúsculas para comparar.</summary>
    public static string NormalizeRoot(string? url)
    {
        var b = (url ?? "").Trim().TrimEnd('/');
        if (b.EndsWith("/api/v1", StringComparison.OrdinalIgnoreCase)) b = b[..^"/api/v1".Length].TrimEnd('/');
        return b;
    }

    /// <summary>
    /// O login Dev só vai para https; http apenas na própria máquina (localhost, host.docker.internal)
    /// ou em IP de rede privada (10/8, 172.16/12, 192.168/16), como num ensaio local.
    /// </summary>
    public static bool IsSafeRemoteAddress(string? url)
    {
        if (!Uri.TryCreate(NormalizeRoot(url), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme == Uri.UriSchemeHttps) return true;
        if (uri.Scheme != Uri.UriSchemeHttp) return false;
        if (uri.IsLoopback || uri.Host.Equals("host.docker.internal", StringComparison.OrdinalIgnoreCase)) return true;
        if (!System.Net.IPAddress.TryParse(uri.Host, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
    }

    /// <summary>
    /// A loja local usa um backend próprio (endereço + login do Back preenchidos e diferente do remoto da
    /// plataforma)? Nesse caso cardápio e pedidos vêm desse backend e o remoto só fornece a cobrança.
    /// </summary>
    public static bool HasOwnBackend(string? backUrl, bool hasCredentials, string remoteRoot)
    {
        var own = NormalizeRoot(backUrl);
        return hasCredentials && own.Length > 0
            && !string.Equals(own, NormalizeRoot(remoteRoot), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Casa uma loja do remoto com a local: mesmo registro (Id) primeiro, depois o slug.</summary>
    public static BackupLocalMatch Match(
        BackupIndexRow remote,
        IReadOnlyList<BackupIndexRow> local,
        IReadOnlyDictionary<string, int> localStoresBySlug,
        string remoteRoot)
    {
        var hit = local.FirstOrDefault(l => l.Id == remote.Id);
        var by = hit is null ? null : "id";
        if (hit is null && !string.IsNullOrWhiteSpace(remote.Slug))
        {
            hit = local.FirstOrDefault(l => string.Equals(l.Slug, remote.Slug, StringComparison.OrdinalIgnoreCase));
            if (hit is not null) by = "slug";
        }

        if (hit is not null)
        {
            // Registro sem loja ligada: aproveita a loja local de mesmo slug, se existir.
            var storeId = hit.StoreId ?? SlugStore(remote.Slug, localStoresBySlug);
            return new BackupLocalMatch(hit.Id, storeId, by, HasOwnBackend(hit.BackUrl, hit.HasBackCredentials, remoteRoot));
        }

        var orphan = SlugStore(remote.Slug, localStoresBySlug);
        return orphan is null
            ? new BackupLocalMatch(null, null, null, false)
            : new BackupLocalMatch(null, orphan, "slug", false);
    }

    private static int? SlugStore(string? slug, IReadOnlyDictionary<string, int> bySlug) =>
        !string.IsNullOrWhiteSpace(slug) && bySlug.TryGetValue(slug.Trim().ToLowerInvariant(), out var id) ? id : null;

    // /uploads/... relativo ou absoluto (http/https). Só letras, números e . _ - / no caminho.
    private static readonly Regex UploadRef = new(
        @"(?:https?://[A-Za-z0-9.\-:]+)?/uploads/[A-Za-z0-9._\-/]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Caminhos relativos a /uploads citados no texto (logo, ícone, fotos, galeria…), sem repetir.
    /// Endereços absolutos só valem se forem do próprio remoto. Caminhos com ".." são ignorados.
    /// </summary>
    public static IReadOnlyList<string> UploadPaths(string text, string remoteRoot)
    {
        var root = NormalizeRoot(remoteRoot);
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in UploadRef.Matches(text ?? ""))
        {
            var value = m.Value;
            if (value.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                var at = value.IndexOf("/uploads/", StringComparison.Ordinal);
                if (root.Length == 0 || !string.Equals(value[..at], root, StringComparison.OrdinalIgnoreCase)) continue;
                value = value[at..];
            }
            var rel = SafeUploadRelative(value);
            if (rel is not null && seen.Add(rel)) result.Add(rel);
        }
        return result;
    }

    /// <summary>Parte depois de "/uploads/" se for segura para gravar no disco local; senão null.</summary>
    public static string? SafeUploadRelative(string path)
    {
        if (!path.StartsWith("/uploads/", StringComparison.Ordinal)) return null;
        var rel = path["/uploads/".Length..].TrimEnd('/');
        if (rel.Length == 0 || rel.StartsWith('/')) return null;
        var parts = rel.Split('/');
        if (parts.Any(p => p.Length == 0 || p == "." || p == "..")) return null;
        // Precisa de extensão de arquivo no fim (evita "pastas" soltas).
        return parts[^1].Contains('.') ? rel : null;
    }

    /// <summary>Valor de comparação de uma linha pela chave da tabela.</summary>
    public static string? KeyOf(JsonObject row, string key)
    {
        if (key == "ProductId+IngredientId")
            return $"{row["ProductId"]}|{row["IngredientId"]}";
        return row[key]?.ToString();
    }

    /// <summary>Compara as linhas de uma tabela entre local e remoto (pela chave, ignorando ids que mudam).</summary>
    public static BackupTableDiff CompareTable(string table, IReadOnlyList<JsonObject> local, IReadOnlyList<JsonObject> remote)
    {
        var key = CompareKey(table);
        var ignored = CompareIgnored(table);
        var localByKey = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var row in local) if (KeyOf(row, key) is { } k) localByKey[k] = row;
        var remoteByKey = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var row in remote) if (KeyOf(row, key) is { } k) remoteByKey[k] = row;

        int onlyLocal = localByKey.Keys.Count(k => !remoteByKey.ContainsKey(k));
        int onlyRemote = 0, changed = 0;
        foreach (var (k, row) in remoteByKey)
        {
            if (!localByKey.TryGetValue(k, out var other)) { onlyRemote++; continue; }
            if (!SameRow(row, other, ignored)) changed++;
        }
        return new BackupTableDiff(table, local.Count, remote.Count, onlyLocal, onlyRemote, changed);
    }

    /// <summary>Linhas iguais nos campos que as duas têm (coluna que só um lado tem não conta como diferença).</summary>
    public static bool SameRow(JsonObject a, JsonObject b, IReadOnlySet<string> ignored)
    {
        foreach (var (name, value) in a)
        {
            if (ignored.Contains(name) || !b.ContainsKey(name)) continue;
            if (!JsonNode.DeepEquals(value, b[name])) return false;
        }
        return true;
    }

    /// <summary>Campos do registro da plataforma que diferem (para mostrar na comparação).</summary>
    public static IReadOnlyList<BackupFieldDiff> PlatformDiffs(JsonObject? local, JsonObject remote) =>
        FieldDiffs(local, remote, PlatformCompareIgnored, "");

    /// <summary>Campos da configuração da loja (stores) que diferem, com o prefixo "Loja.".</summary>
    public static IReadOnlyList<BackupFieldDiff> StoreDiffs(JsonObject? local, JsonObject? remote) =>
        remote is null ? [] : FieldDiffs(local, remote, new HashSet<string> { "Id" }, "Loja.");

    private static List<BackupFieldDiff> FieldDiffs(JsonObject? local, JsonObject remote, IReadOnlySet<string> ignored, string prefix)
    {
        var diffs = new List<BackupFieldDiff>();
        foreach (var (name, value) in remote)
        {
            if (ignored.Contains(name)) continue;
            var other = local?[name];
            if (local is not null && !local.ContainsKey(name)) continue;
            if (local is not null && JsonNode.DeepEquals(value, other)) continue;
            diffs.Add(new BackupFieldDiff(prefix + name, Show(other), Show(value)));
        }
        return diffs;
    }

    private static string? Show(JsonNode? node)
    {
        if (node is null) return null;
        var text = node is JsonValue v && v.TryGetValue<string>(out var s) ? s : node.ToJsonString();
        return text.Length > 120 ? text[..117] + "…" : text;
    }

    /// <summary>Pagamentos do PaymentsJson: quantidade e soma dos não estornados.</summary>
    public static (int Count, decimal Total) PaymentsSummary(string? paymentsJson)
    {
        if (string.IsNullOrWhiteSpace(paymentsJson)) return (0, 0);
        try
        {
            if (JsonNode.Parse(paymentsJson) is not JsonArray list) return (0, 0);
            decimal total = 0;
            foreach (var item in list.OfType<JsonObject>())
            {
                var reversed = item["ReversedAt"] ?? item["reversedAt"];
                if (reversed is not null && reversed.GetValueKind() != System.Text.Json.JsonValueKind.Null) continue;
                var amount = item["Amount"] ?? item["amount"];
                if (amount is JsonValue av && av.TryGetValue<decimal>(out var d)) total += d;
            }
            return (list.Count, total);
        }
        catch (System.Text.Json.JsonException)
        {
            return (0, 0);
        }
    }
}
