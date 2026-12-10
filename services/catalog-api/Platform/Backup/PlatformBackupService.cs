using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Catalog.Api.Repositories;
using Catalog.Api.Services;
using Npgsql;

namespace Catalog.Api.Platform.Backup;

/// <summary>Loja na exportação (lista resumida, sem dados de conexão).</summary>
public sealed record BackupIndexItem(
    Guid Id,
    string Name,
    int? StoreId,
    string? Slug,
    string? Plan,
    string Status,
    bool Active,
    DateTime? DeletedAt,
    DateTime? NextDueAt,
    DateTime? LastPaymentAt,
    int Payments,
    decimal PaymentsTotal,
    DateTime UpdatedAt,
    int Products,
    int Orders,
    DateTime? LastOrderAt);

/// <summary>Loja do remoto com a situação da loja local correspondente.</summary>
public sealed record RemoteBackupStore(
    BackupIndexItem Remote,
    BackupLocalMatch Match,
    BackupIndexItem? Local);

public sealed record RemoteBackupList(string RemoteBaseUrl, List<RemoteBackupStore> Stores);

public sealed record BackupCompareResult(
    Guid Id,
    string Name,
    string Mode,
    bool ExistsLocal,
    List<BackupTableDiff> Tables,
    List<BackupFieldDiff> Platform,
    int PaymentsLocal,
    int PaymentsRemote,
    decimal PaymentsTotalLocal,
    decimal PaymentsTotalRemote,
    List<string> Warnings);

public sealed record BackupTableCount(string Table, int Rows);

public sealed record BackupRunResult(
    Guid Id,
    string Name,
    string? Slug,
    string Mode,
    bool Created,
    int? StoreId,
    List<BackupTableCount> Tables,
    int Payments,
    int ImagesDownloaded,
    int ImagesExisting,
    int ImagesFailed,
    string? File,
    List<string> Warnings);

/// <summary>
/// Backup das lojas do remoto para o local (botão "Ferramentas" de /admin/lojas, perfil Dev).
///
/// Remoto = outro catalog-api desta mesma versão (produção), acessado com o login Dev de
/// <c>Tools:RemoteBaseUrl</c> + <c>Tools:RemoteDevUsername</c>/<c>Tools:RemoteDevPassword</c> (só no
/// servidor). Ele serve <c>GET /api/v1/admin/tools/export</c> (lista) e <c>…/export/{id}</c> (tudo de
/// uma loja: registro da plataforma com cobrança e pagamentos, loja, cardápio, mesas, pedidos,
/// configuração e histórico; nunca usuários, senhas ou credenciais de conexão).
///
/// O backup espelha: o que o local tinha daquela loja é substituído pelo remoto, numa transação;
/// loja que não existe no local é criada. Loja local com backend próprio (Fabin) recebe do remoto só
/// o registro da plataforma (cobrança); cardápio e pedidos vêm do backend dela (ferramentas antigas).
/// Só PostgreSQL. Uma operação por vez.
/// </summary>
public sealed class PlatformBackupService(
    string? conn,
    IHttpClientFactory http,
    IConfiguration config,
    IWebHostEnvironment env,
    CatalogCacheInvalidator catalogCache,
    PlatformOverviewService overview,
    IPlatformAuditLog audit,
    RemoteStoreToolsService legacyTools,
    ILogger<PlatformBackupService> logger)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly object TokenLock = new();
    private static (string Key, string Token, DateTime Until)? _token;
    private const int BackupFilesKept = 10;
    private const int MaxImages = 3000;

    public bool IsAvailable => !string.IsNullOrWhiteSpace(conn);

    private string RemoteRoot => PlatformBackupRules.NormalizeRoot(config["Tools:RemoteBaseUrl"]);

    // ───────────────────────────── Exportação (lado remoto) ─────────────────────────────

    /// <summary>Lista resumida das lojas deste servidor (o que o outro lado mostra para escolher).</summary>
    public async Task<List<BackupIndexItem>> IndexAsync(CancellationToken ct) =>
        (await LocalIndexAsync(ct)).Select(r => r.Item).ToList();

    /// <summary>Tudo de uma loja deste servidor, ou null se o registro não existe.</summary>
    public Task<JsonObject?> ExportAsync(Guid platformId, CancellationToken ct) =>
        WithBypassAsync((c, tx, t) => ExportCoreAsync(c, tx, platformId, null, t), ct);

    private sealed record LocalIndexRow(BackupIndexItem Item, string? BackUrl, bool HasCredentials);

    private async Task<List<LocalIndexRow>> LocalIndexAsync(CancellationToken ct) =>
        await WithBypassAsync(async (c, tx, t) =>
        {
            const string sql = """
                SELECT p."Id", p."Name", p."StoreId", s."Slug", p."Plan", p."Status", p."Active", p."DeletedAt",
                       p."NextDueAt", p."LastPaymentAt", p."PaymentsJson", p."UpdatedAt", p."BackUrl",
                       (coalesce(p."BackUsername", '') <> '' AND coalesce(p."BackPassword", '') <> ''),
                       (SELECT count(*) FROM products x WHERE x."StoreId" = p."StoreId"),
                       (SELECT count(*) FROM orders o WHERE o."StoreId" = p."StoreId"),
                       (SELECT max(o."CreatedAtUtc") FROM orders o WHERE o."StoreId" = p."StoreId")
                FROM platform_stores p LEFT JOIN stores s ON s."Id" = p."StoreId"
                ORDER BY p."CreatedAt"
                """;
            var rows = new List<LocalIndexRow>();
            await using var cmd = new NpgsqlCommand(sql, c, tx);
            await using var r = await cmd.ExecuteReaderAsync(t);
            while (await r.ReadAsync(t))
            {
                var (payments, total) = PlatformBackupRules.PaymentsSummary(r.IsDBNull(10) ? null : r.GetString(10));
                rows.Add(new LocalIndexRow(
                    new BackupIndexItem(
                        r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetInt32(2), r.IsDBNull(3) ? null : r.GetString(3),
                        r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5), r.GetBoolean(6), Utc(r, 7), Utc(r, 8), Utc(r, 9),
                        payments, total, DateTime.SpecifyKind(r.GetDateTime(11), DateTimeKind.Utc),
                        (int)r.GetInt64(14), (int)r.GetInt64(15), Utc(r, 16)),
                    r.IsDBNull(12) ? null : r.GetString(12),
                    r.GetBoolean(13)));
            }
            return rows;
        }, ct);

    private static DateTime? Utc(NpgsqlDataReader r, int i) =>
        r.IsDBNull(i) ? null : DateTime.SpecifyKind(r.GetDateTime(i), DateTimeKind.Utc);

    private static async Task<JsonObject?> ExportCoreAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid? platformId, int? storeIdHint, CancellationToken ct)
    {
        JsonObject? platform = null;
        if (platformId is { } pid)
        {
            platform = await JsonRowAsync(c, tx, """SELECT row_to_json(p) FROM platform_stores p WHERE p."Id" = @id""", ("id", pid), ct);
            if (platform is null) return null;
            foreach (var col in PlatformBackupRules.MachineColumns) platform.Remove(col);
        }

        var storeId = platform?["StoreId"] is JsonValue sv && sv.TryGetValue<int>(out var sid) ? sid : storeIdHint;
        var result = new JsonObject
        {
            ["formatVersion"] = PlatformBackupRules.FormatVersion,
            ["exportedAt"] = DateTime.UtcNow.ToString("O"),
            ["platformStore"] = platform,
        };

        var tables = new JsonObject();
        if (storeId is { } s)
        {
            result["store"] = await JsonRowAsync(c, tx, """SELECT row_to_json(x) FROM stores x WHERE x."Id" = @s""", ("s", s), ct);
            foreach (var table in PlatformBackupRules.StoreTables)
            {
                var sql = table == "product_ingredients"
                    ? """SELECT coalesce(json_agg(pi), '[]') FROM (SELECT pi.* FROM product_ingredients pi JOIN products p ON p."Id" = pi."ProductId" WHERE p."StoreId" = @s) pi"""
                    : $"""SELECT coalesce(json_agg(x), '[]') FROM (SELECT * FROM {table} WHERE "StoreId" = @s) x""";
                tables[table] = await JsonValueAsync(c, tx, sql, ("s", s), ct) ?? new JsonArray();
            }
        }
        else
        {
            result["store"] = null;
            foreach (var table in PlatformBackupRules.StoreTables) tables[table] = new JsonArray();
        }
        result["tables"] = tables;

        result["audit"] = platformId is { } aid
            ? await JsonValueAsync(c, tx,
                """SELECT coalesce(json_agg(a ORDER BY a."At"), '[]') FROM (SELECT * FROM platform_audit WHERE "PlatformStoreId" = @id ORDER BY "At" DESC LIMIT 5000) a""",
                ("id", aid), ct) ?? new JsonArray()
            : new JsonArray();
        return result;
    }

    // ───────────────────────────── Lado local: lista, comparação e backup ─────────────────────────────

    /// <summary>Lojas do remoto com a loja local correspondente.</summary>
    public async Task<RemoteBackupList> ListRemoteAsync(CancellationToken ct)
    {
        var remote = await RemoteGetAsync<List<BackupIndexItem>>("/api/v1/admin/tools/export", ct) ?? [];
        var local = await LocalIndexAsync(ct);
        var bySlug = await LocalStoresBySlugAsync(ct);
        var localRows = local.Select(l => new BackupIndexRow(l.Item.Id, l.Item.StoreId, l.Item.Slug, l.BackUrl, l.HasCredentials)).ToList();

        var stores = remote.Select(item =>
        {
            var match = PlatformBackupRules.Match(new BackupIndexRow(item.Id, item.StoreId, item.Slug), localRows, bySlug, RemoteRoot);
            var localItem = match.PlatformId is { } pid ? local.First(l => l.Item.Id == pid).Item : null;
            return new RemoteBackupStore(item, match, localItem);
        }).ToList();
        return new RemoteBackupList(RemoteRoot, stores);
    }

    /// <summary>Compara a loja do remoto com a local, sem alterar nada.</summary>
    public async Task<BackupCompareResult> CompareAsync(Guid remoteId, CancellationToken ct)
    {
        var export = await FetchExportAsync(remoteId, ct);
        var (match, remotePlatform, remoteSlug) = await ResolveAsync(export, ct);
        var name = remotePlatform["Name"]?.ToString() ?? remoteSlug ?? remoteId.ToString();
        var warnings = new List<string>();

        var localExport = match.PlatformId is not null || match.StoreId is not null
            ? await WithBypassAsync((c, tx, t) => ExportCoreAsync(c, tx, match.PlatformId, match.StoreId, t), ct)
            : null;
        var localPlatform = localExport?["platformStore"] as JsonObject;

        var tables = new List<BackupTableDiff>();
        var mode = match.OwnBackend ? "own-backend" : "mirror";
        if (match.OwnBackend && match.StoreId is { } ownStore)
        {
            warnings.Add("Loja com backend próprio: cardápio e pedidos são comparados com ele; do remoto vem só a cobrança.");
            try
            {
                var report = await legacyTools.CompareAsync(ownStore, ct);
                tables.Add(new BackupTableDiff("categories", report.CategoriesLocal, report.CategoriesRemote, report.CategoriesOnlyLocal.Count, report.CategoriesOnlyRemote.Count, 0));
                tables.Add(new BackupTableDiff("products", report.ProductsLocal, report.ProductsRemote, report.ProductsOnlyLocal.Count, report.ProductsOnlyRemote.Count, report.ChangedProducts.Count));
                tables.Add(new BackupTableDiff("ingredients", report.IngredientsLocal, report.IngredientsRemote, report.IngredientsOnlyLocal.Count, report.IngredientsOnlyRemote.Count, 0));
                warnings.AddRange(report.Warnings);
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
            {
                warnings.Add($"Backend próprio: {ex.Message}");
            }
        }
        else
        {
            foreach (var table in PlatformBackupRules.StoreTables)
                tables.Add(PlatformBackupRules.CompareTable(table, Rows(localExport, table), Rows(export, table)));
        }

        var (pl, tl) = PlatformBackupRules.PaymentsSummary(localPlatform?["PaymentsJson"]?.ToString());
        var (pr, tr) = PlatformBackupRules.PaymentsSummary(remotePlatform["PaymentsJson"]?.ToString());
        return new BackupCompareResult(
            remoteId, name, mode, match.PlatformId is not null || match.StoreId is not null, tables,
            PlatformBackupRules.PlatformDiffs(localPlatform, remotePlatform)
                .Concat(match.OwnBackend ? [] : PlatformBackupRules.StoreDiffs(localExport?["store"] as JsonObject, export["store"] as JsonObject))
                .ToList(),
            pl, pr, tl, tr, warnings);
    }

    /// <summary>Baixa tudo da loja do remoto para o local (espelho). Uma operação por vez.</summary>
    public async Task<BackupRunResult> BackupAsync(Guid remoteId, string actor, CancellationToken ct)
    {
        if (!await Gate.WaitAsync(TimeSpan.FromSeconds(1), ct))
            throw new InvalidOperationException("Já há um backup em andamento. Aguarde terminar.");
        try
        {
            return await BackupCoreAsync(remoteId, actor, ct);
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<BackupRunResult> BackupCoreAsync(Guid remoteId, string actor, CancellationToken ct)
    {
        var export = await FetchExportAsync(remoteId, ct);
        var (match, remotePlatform, remoteSlug) = await ResolveAsync(export, ct);
        var name = remotePlatform["Name"]?.ToString() ?? remoteSlug ?? remoteId.ToString();
        var warnings = new List<string>();
        var file = await SaveExportFileAsync(export, remoteSlug ?? remoteId.ToString("N"), warnings, ct);

        if (config.GetValue("Payments:Enabled", false))
            warnings.Add("A cobrança automática (Asaas) está ligada neste ambiente: o backup traz os ids de cliente/assinatura do remoto. Use só chave de sandbox aqui.");

        if (match.OwnBackend && match.StoreId is { } ownStore)
            return await BackupOwnBackendAsync(remoteId, name, remoteSlug, ownStore, match, remotePlatform, file, warnings, actor, ct);

        var outcome = await WithBypassAsync((c, tx, t) => MirrorAsync(c, tx, export, match, t), ct);
        InvalidateCaches(outcome.StoreId, remoteSlug);

        var (downloaded, existing, failed) = await DownloadUploadsAsync(export.ToJsonString(), warnings, ct);
        var (payments, _) = PlatformBackupRules.PaymentsSummary(remotePlatform["PaymentsJson"]?.ToString());
        await audit.LogAsync(actor, "tools.backup", remoteId, outcome.StoreId,
            new { mode = "mirror", created = outcome.Created, tables = outcome.Tables.ToDictionary(x => x.Table, x => x.Rows), payments }, ct);

        return new BackupRunResult(remoteId, name, remoteSlug, "mirror", outcome.Created, outcome.StoreId, outcome.Tables,
            payments, downloaded, existing, failed, file, warnings);
    }

    private async Task<BackupRunResult> BackupOwnBackendAsync(
        Guid remoteId, string name, string? slug, int storeId, BackupLocalMatch match, JsonObject remotePlatform,
        string? file, List<string> warnings, string actor, CancellationToken ct)
    {
        // 1) Cobrança e dados da plataforma: do remoto, mantendo a loja e as conexões locais.
        await WithBypassAsync(async (c, tx, t) =>
        {
            await ReplacePlatformRowAsync(c, tx, remotePlatform, match.PlatformId, storeId, t);
            return 0;
        }, ct);
        InvalidateCaches(storeId, slug);

        // 2) Cardápio, configuração e pedidos: do backend próprio (mantém itens que só existem no local).
        var tables = new List<BackupTableCount>();
        try
        {
            var sync = await legacyTools.SyncFromRemoteAsync(storeId, dryRun: false, skipDelete: true, selection: null, ct);
            tables.Add(new BackupTableCount("categories", sync.CategoriesSynced));
            tables.Add(new BackupTableCount("ingredients", sync.IngredientsSynced));
            tables.Add(new BackupTableCount("products", sync.ProductsSynced));
            warnings.AddRange(sync.Warnings);
            if (sync.Error is not null) warnings.Add(sync.Error);
            var orders = await legacyTools.SyncOrdersAsync(storeId, dryRun: false, ct);
            tables.Add(new BackupTableCount("orders", orders.OrdersCreated + orders.OrdersReplaced + orders.OrdersEqual));
            warnings.AddRange(orders.Warnings);
            if (orders.OrdersFailed > 0) warnings.Add($"{orders.OrdersFailed} pedido(s) não foram gravados.");
            if (orders.Error is not null) warnings.Add(orders.Error);

            var (payments, _) = PlatformBackupRules.PaymentsSummary(remotePlatform["PaymentsJson"]?.ToString());
            await audit.LogAsync(actor, "tools.backup", remoteId, storeId,
                new { mode = "own-backend", tables = tables.ToDictionary(x => x.Table, x => x.Rows), payments }, ct);
            return new BackupRunResult(remoteId, name, slug, "own-backend", false, storeId, tables, payments,
                sync.ImagesDownloaded, sync.ImagesExisting, sync.ImagesFailed, file, warnings);
        }
        finally
        {
            InvalidateCaches(storeId, slug);
        }
    }

    // ───────────────────────────── Espelho (transação) ─────────────────────────────

    private sealed record MirrorOutcome(int? StoreId, bool Created, List<BackupTableCount> Tables);

    private async Task<MirrorOutcome> MirrorAsync(NpgsqlConnection c, NpgsqlTransaction tx, JsonObject export, BackupLocalMatch match, CancellationToken ct)
    {
        var remotePlatform = (JsonObject)export["platformStore"]!;
        var remoteStore = export["store"] as JsonObject;
        var counts = new List<BackupTableCount>();
        int? storeId = match.StoreId;
        var created = false;

        if (remoteStore is not null)
        {
            var storeCols = await ColumnsAsync(c, tx, "stores", ct);
            if (storeId is { } existing && await ExistsAsync(c, tx, """SELECT 1 FROM stores WHERE "Id" = @v""", existing, ct))
            {
                await UpdateRowAsync(c, tx, "stores", remoteStore, storeCols, existing, ct);
            }
            else
            {
                storeId = await InsertReturningIdAsync(c, tx, "stores", remoteStore, storeCols, ct);
                created = true;
            }
        }

        if (storeId is { } s)
        {
            var rows = PlatformBackupRules.StoreTables.ToDictionary(t => t, t => Rows(export, t).Select(r => (JsonObject)r.DeepClone()).ToList());
            foreach (var table in PlatformBackupRules.StoreTables)
                foreach (var row in rows[table])
                    if (row.ContainsKey("StoreId")) row["StoreId"] = s;

            await EnsureNoForeignIdsAsync(c, tx, s, rows, ct);

            // Apaga o que o local tinha da loja (pedidos e mesas também) e grava o remoto.
            foreach (var sql in new[]
            {
                """DELETE FROM products WHERE "StoreId" = @s""",
                """DELETE FROM categories WHERE "StoreId" = @s""",
                """DELETE FROM ingredients WHERE "StoreId" = @s""",
                """DELETE FROM orders WHERE "StoreId" = @s""",
                """DELETE FROM store_tables WHERE "StoreId" = @s""",
                """DELETE FROM store_onboarding WHERE "StoreId" = @s""",
            })
                await ExecAsync(c, tx, sql, ("s", s), ct);

            foreach (var table in new[] { "categories", "ingredients", "products", "product_ingredients", "store_onboarding" })
                counts.Add(new BackupTableCount(table, await InsertRowsAsync(c, tx, table, rows[table], await ColumnsAsync(c, tx, table, ct), keepId: true, ct)));

            // Mesas e pedidos: mantêm o Id do remoto quando ele está livre no local; senão ganham outro
            // (os pedidos acompanham a nova mesa).
            var tableIds = await InsertWithFreeIdsAsync(c, tx, "store_tables", rows["store_tables"], ct);
            counts.Add(new BackupTableCount("store_tables", rows["store_tables"].Count));
            foreach (var order in rows["orders"])
                if (order["TableId"] is JsonValue tv && tv.TryGetValue<int>(out var oldTable) && tableIds.TryGetValue(oldTable, out var newTable))
                    order["TableId"] = newTable;
            await InsertWithFreeIdsAsync(c, tx, "orders", rows["orders"], ct);
            counts.Add(new BackupTableCount("orders", rows["orders"].Count));

            foreach (var table in new[] { "orders", "store_tables", "stores" })
                await ExecAsync(c, tx,
                    $"""SELECT setval(pg_get_serial_sequence('{table}', 'Id'), greatest((SELECT coalesce(max("Id"), 0) FROM {table}), 1))""",
                    null, ct);
        }

        await ReplacePlatformRowAsync(c, tx, remotePlatform, match.PlatformId, storeId, ct);

        // Histórico da loja: o do remoto substitui o local.
        var remoteId = Guid.Parse(remotePlatform["Id"]!.ToString());
        await ExecAsync(c, tx, """DELETE FROM platform_audit WHERE "PlatformStoreId" = @id""", ("id", remoteId), ct);
        if (match.PlatformId is { } localPid && localPid != remoteId)
            await ExecAsync(c, tx, """DELETE FROM platform_audit WHERE "PlatformStoreId" = @id""", ("id", localPid), ct);
        var auditRows = (export["audit"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Select(r =>
        {
            var copy = (JsonObject)r.DeepClone();
            copy.Remove("Id");
            copy["StoreId"] = storeId is { } sid ? JsonValue.Create(sid) : null;
            return copy;
        }).ToList();
        await InsertRowsAsync(c, tx, "platform_audit", auditRows, await ColumnsAsync(c, tx, "platform_audit", ct), keepId: false, ct);

        return new MirrorOutcome(storeId, created, counts);
    }

    /// <summary>
    /// Troca o registro local da plataforma pelo do remoto (mesmo Id do remoto), mantendo as colunas de
    /// conexão do registro local e ligando à loja local.
    /// </summary>
    private static async Task ReplacePlatformRowAsync(NpgsqlConnection c, NpgsqlTransaction tx, JsonObject remotePlatform, Guid? localPlatformId, int? storeId, CancellationToken ct)
    {
        var row = (JsonObject)remotePlatform.DeepClone();
        var remoteId = Guid.Parse(row["Id"]!.ToString());
        foreach (var col in PlatformBackupRules.MachineColumns) row.Remove(col);

        if (localPlatformId is { } pid)
        {
            var local = await JsonRowAsync(c, tx, """SELECT row_to_json(p) FROM platform_stores p WHERE p."Id" = @id""", ("id", pid), ct);
            if (local is not null)
                foreach (var col in PlatformBackupRules.MachineColumns)
                    if (local[col] is { } value) row[col] = value.DeepClone();
            await ExecAsync(c, tx, """DELETE FROM platform_stores WHERE "Id" = @id""", ("id", pid), ct);
        }
        await ExecAsync(c, tx, """DELETE FROM platform_stores WHERE "Id" = @id""", ("id", remoteId), ct);
        row["StoreId"] = storeId is { } s ? JsonValue.Create(s) : null;
        await InsertRowsAsync(c, tx, "platform_stores", [row], await ColumnsAsync(c, tx, "platform_stores", ct), keepId: true, ct);
    }

    /// <summary>
    /// Ids de texto (categorias, produtos, ingredientes) e números de pedido são únicos no banco todo:
    /// se algum já pertence a outra loja local, para antes de gravar (nada é alterado).
    /// </summary>
    private static async Task EnsureNoForeignIdsAsync(NpgsqlConnection c, NpgsqlTransaction tx, int storeId, Dictionary<string, List<JsonObject>> rows, CancellationToken ct)
    {
        foreach (var (table, key) in new[] { ("categories", "Id"), ("products", "Id"), ("ingredients", "Id"), ("orders", "OrderId") })
        {
            var ids = rows[table].Select(r => r[key]?.ToString()).OfType<string>().Distinct().ToArray();
            if (ids.Length == 0) continue;
            await using var cmd = new NpgsqlCommand($"""SELECT "{key}", "StoreId" FROM {table} WHERE "{key}" = ANY(@ids) AND "StoreId" <> @s LIMIT 3""", c, tx);
            cmd.Parameters.AddWithValue("ids", ids);
            cmd.Parameters.AddWithValue("s", storeId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var clashes = new List<string>();
            while (await r.ReadAsync(ct)) clashes.Add($"{r.GetString(0)} (loja local {r.GetInt32(1)})");
            if (clashes.Count > 0)
                throw new InvalidOperationException(
                    $"Nada foi alterado: {table} do remoto usa id(s) que já pertencem a outra loja local: {string.Join(", ", clashes)}.");
        }
    }

    // ───────────────────────────── SQL genérico ─────────────────────────────

    private static string Q(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    private static async Task<HashSet<string>> ColumnsAsync(NpgsqlConnection c, NpgsqlTransaction tx, string table, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT column_name FROM information_schema.columns WHERE table_schema = 'public' AND table_name = @t", c, tx);
        cmd.Parameters.AddWithValue("t", table);
        var set = new HashSet<string>(StringComparer.Ordinal);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) set.Add(r.GetString(0));
        return set;
    }

    /// <summary>
    /// Insere as linhas pelo nome das colunas (json_populate_recordset): colunas que o local não tem são
    /// ignoradas; colunas que o remoto não tem ficam com o padrão do banco local.
    /// </summary>
    private static async Task<int> InsertRowsAsync(NpgsqlConnection c, NpgsqlTransaction tx, string table, IReadOnlyList<JsonObject> rows, HashSet<string> columns, bool keepId, CancellationToken ct)
    {
        if (rows.Count == 0) return 0;
        foreach (var group in rows.GroupBy(r => string.Join(",", r.Select(kv => kv.Key).Where(columns.Contains).Where(k => keepId || k != "Id").OrderBy(k => k, StringComparer.Ordinal))))
        {
            if (group.Key.Length == 0) continue;
            var cols = string.Join(", ", group.Key.Split(',').Select(Q));
            var json = new JsonArray(group.Select(r => (JsonNode)r.DeepClone()).ToArray()).ToJsonString();
            await ExecAsync(c, tx, $"INSERT INTO {table} ({cols}) SELECT {cols} FROM json_populate_recordset(null::{table}, @rows::json)", ("rows", json), ct);
        }
        return rows.Count;
    }

    private static async Task UpdateRowAsync(NpgsqlConnection c, NpgsqlTransaction tx, string table, JsonObject row, HashSet<string> columns, int id, CancellationToken ct)
    {
        var keys = row.Select(kv => kv.Key).Where(k => k != "Id" && columns.Contains(k)).ToList();
        if (keys.Count == 0) return;
        var cols = string.Join(", ", keys.Select(Q));
        var sql = keys.Count == 1
            ? $"""UPDATE {table} SET {cols} = (SELECT {cols} FROM json_populate_record(null::{table}, @row::json)) WHERE "Id" = @id"""
            : $"""UPDATE {table} SET ({cols}) = (SELECT {cols} FROM json_populate_record(null::{table}, @row::json)) WHERE "Id" = @id""";
        await using var cmd = new NpgsqlCommand(sql, c, tx);
        cmd.Parameters.AddWithValue("row", row.ToJsonString());
        cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<int> InsertReturningIdAsync(NpgsqlConnection c, NpgsqlTransaction tx, string table, JsonObject row, HashSet<string> columns, CancellationToken ct)
    {
        var keys = row.Select(kv => kv.Key).Where(k => k != "Id" && columns.Contains(k)).ToList();
        var cols = string.Join(", ", keys.Select(Q));
        await using var cmd = new NpgsqlCommand(
            $"""INSERT INTO {table} ({cols}) SELECT {cols} FROM json_populate_record(null::{table}, @row::json) RETURNING "Id" """, c, tx);
        cmd.Parameters.AddWithValue("row", row.ToJsonString());
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    /// <summary>Insere mantendo o Id quando está livre no local; os demais ganham Id novo. Devolve Id antigo → novo.</summary>
    private static async Task<Dictionary<int, int>> InsertWithFreeIdsAsync(NpgsqlConnection c, NpgsqlTransaction tx, string table, List<JsonObject> rows, CancellationToken ct)
    {
        var map = new Dictionary<int, int>();
        if (rows.Count == 0) return map;
        var columns = await ColumnsAsync(c, tx, table, ct);
        var ids = rows.Select(r => r["Id"] is JsonValue v && v.TryGetValue<int>(out var id) ? id : 0).Where(id => id > 0).ToArray();
        var taken = new HashSet<int>();
        await using (var cmd = new NpgsqlCommand($"""SELECT "Id" FROM {table} WHERE "Id" = ANY(@ids)""", c, tx))
        {
            cmd.Parameters.AddWithValue("ids", ids);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) taken.Add(r.GetInt32(0));
        }

        var free = rows.Where(r => r["Id"] is JsonValue v && v.TryGetValue<int>(out var id) && id > 0 && !taken.Contains(id)).ToList();
        await InsertRowsAsync(c, tx, table, free, columns, keepId: true, ct);
        foreach (var row in rows.Except(free))
        {
            var oldId = row["Id"] is JsonValue v && v.TryGetValue<int>(out var id) ? id : 0;
            var newId = await InsertReturningIdAsync(c, tx, table, row, columns, ct);
            if (oldId > 0) map[oldId] = newId;
        }
        return map;
    }

    private static async Task ExecAsync(NpgsqlConnection c, NpgsqlTransaction tx, string sql, (string Name, object Value)? param, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, c, tx);
        if (param is { } p) cmd.Parameters.AddWithValue(p.Name, p.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<bool> ExistsAsync(NpgsqlConnection c, NpgsqlTransaction tx, string sql, int value, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, c, tx);
        cmd.Parameters.AddWithValue("v", value);
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }

    private static async Task<JsonObject?> JsonRowAsync(NpgsqlConnection c, NpgsqlTransaction tx, string sql, (string Name, object Value) param, CancellationToken ct) =>
        await JsonValueAsync(c, tx, sql, param, ct) as JsonObject;

    private static async Task<JsonNode?> JsonValueAsync(NpgsqlConnection c, NpgsqlTransaction tx, string sql, (string Name, object Value) param, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, c, tx);
        cmd.Parameters.AddWithValue(param.Name, param.Value);
        var value = await cmd.ExecuteScalarAsync(ct);
        return value is null or DBNull ? null : JsonNode.Parse(value.ToString()!);
    }

    private async Task<T> WithBypassAsync<T>(Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<T>> work, CancellationToken ct)
    {
        if (!IsAvailable) throw new InvalidOperationException("Ferramentas disponíveis apenas com Persistence=PostgreSQL.");
        await using var c = new NpgsqlConnection(conn);
        await c.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await using (var setup = new NpgsqlCommand("SET LOCAL row_security = off", c, tx))
            await setup.ExecuteNonQueryAsync(ct);
        var result = await work(c, tx, ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private static List<JsonObject> Rows(JsonObject? export, string table) =>
        (export?["tables"]?[table] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();

    private async Task<Dictionary<string, int>> LocalStoresBySlugAsync(CancellationToken ct) =>
        await WithBypassAsync(async (c, tx, t) =>
        {
            var map = new Dictionary<string, int>(StringComparer.Ordinal);
            await using var cmd = new NpgsqlCommand("""SELECT lower("Slug"), "Id" FROM stores WHERE coalesce("Slug", '') <> ''""", c, tx);
            await using var r = await cmd.ExecuteReaderAsync(t);
            while (await r.ReadAsync(t)) map[r.GetString(0)] = r.GetInt32(1);
            return map;
        }, ct);

    private async Task<(BackupLocalMatch Match, JsonObject Platform, string? Slug)> ResolveAsync(JsonObject export, CancellationToken ct)
    {
        if (export["platformStore"] is not JsonObject platform)
            throw new InvalidOperationException("O remoto não devolveu o registro da loja.");
        var remoteId = Guid.Parse(platform["Id"]!.ToString());
        var slug = export["store"]?["Slug"]?.ToString();
        var local = await LocalIndexAsync(ct);
        var rows = local.Select(l => new BackupIndexRow(l.Item.Id, l.Item.StoreId, l.Item.Slug, l.BackUrl, l.HasCredentials)).ToList();
        var storeId = platform["StoreId"] is JsonValue v && v.TryGetValue<int>(out var sid) ? sid : (int?)null;
        var match = PlatformBackupRules.Match(new BackupIndexRow(remoteId, storeId, slug), rows, await LocalStoresBySlugAsync(ct), RemoteRoot);
        return (match, platform, string.IsNullOrWhiteSpace(slug) ? null : slug);
    }

    private void InvalidateCaches(int? storeId, string? slug)
    {
        if (storeId is { } s) catalogCache.InvalidateStore(s);
        catalogCache.InvalidateSlug(slug);
        catalogCache.InvalidateGlobal();
        overview.Invalidate();
    }

    // ───────────────────────────── Remoto (HTTP) ─────────────────────────────

    private async Task<JsonObject> FetchExportAsync(Guid remoteId, CancellationToken ct)
    {
        var export = await RemoteGetAsync<JsonObject>($"/api/v1/admin/tools/export/{remoteId}", ct)
            ?? throw new InvalidOperationException("O remoto não devolveu a loja.");
        if (export["formatVersion"] is not JsonValue fv || !fv.TryGetValue<int>(out var version) || version != PlatformBackupRules.FormatVersion)
            throw new InvalidOperationException("O remoto está numa versão com outro formato de exportação. Atualize os dois lados.");
        return export;
    }

    private async Task<T?> RemoteGetAsync<T>(string path, CancellationToken ct)
    {
        var root = RemoteRoot;
        var user = config["Tools:RemoteDevUsername"];
        var pass = config["Tools:RemoteDevPassword"];
        if (root.Length == 0 || string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(pass))
            throw new InvalidOperationException(
                "Configure o remoto no .env do catalog-api: TOOLS_REMOTE_BASE_URL (endereço do gateway), TOOLS_REMOTE_DEV_USERNAME e TOOLS_REMOTE_DEV_PASSWORD (login Dev do remoto). Depois reinicie o ambiente.");
        if (!PlatformBackupRules.IsSafeRemoteAddress(root))
            throw new InvalidOperationException("TOOLS_REMOTE_BASE_URL precisa ser https (http só na própria máquina ou rede privada): a senha Dev não trafega sem criptografia.");

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var token = await RemoteTokenAsync(root, user, pass, forceNew: attempt > 0, ct);
            using var client = http.CreateClient("remote-backup");
            using var req = new HttpRequestMessage(HttpMethod.Get, root + path);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp = await client.SendAsync(req, ct);
            if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized && attempt == 0) continue;
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound && path.StartsWith("/api/v1/admin/tools/export", StringComparison.Ordinal))
                throw new InvalidOperationException(path == "/api/v1/admin/tools/export"
                    ? "O remoto ainda não tem a exportação de lojas: publique esta versão do backend no remoto."
                    : "Loja não encontrada no remoto.");
            if (resp.StatusCode == System.Net.HttpStatusCode.Forbidden)
                throw new InvalidOperationException("O remoto recusou o acesso: o login de TOOLS_REMOTE_DEV_USERNAME precisa ser do perfil Dev.");
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException($"O remoto respondeu HTTP {(int)resp.StatusCode} em {path}.");
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            return await JsonSerializer.DeserializeAsync<T>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web), ct);
        }
        throw new InvalidOperationException("O remoto recusou o login Dev.");
    }

    private async Task<string> RemoteTokenAsync(string root, string user, string pass, bool forceNew, CancellationToken ct)
    {
        var key = root + "|" + user;
        lock (TokenLock)
        {
            if (!forceNew && _token is { } cached && cached.Key == key && cached.Until > DateTime.UtcNow) return cached.Token;
        }

        using var client = http.CreateClient("remote-backup");
        using var content = new StringContent(JsonSerializer.Serialize(new { username = user, password = pass }), Encoding.UTF8, "application/json");
        using var resp = await client.PostAsync($"{root}/api/v1/auth/login", content, ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Login Dev no remoto falhou (HTTP {(int)resp.StatusCode}). Confira TOOLS_REMOTE_DEV_USERNAME/PASSWORD.");
        using var json = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var token = json.RootElement.TryGetProperty("token", out var t) ? t.GetString() : null;
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("O remoto não devolveu o token do login Dev.");
        lock (TokenLock) _token = (key, token, DateTime.UtcNow.AddMinutes(20));
        return token;
    }

    // ───────────────────────────── Arquivos ─────────────────────────────

    private string UploadsRoot
    {
        get
        {
            var configured = config["Data:UploadsRoot"];
            return string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(env.ContentRootPath, "wwwroot", "uploads")
                : Path.GetFullPath(Path.IsPathRooted(configured) ? configured : Path.Combine(env.ContentRootPath, configured));
        }
    }

    private string DataRoot
    {
        get
        {
            var configured = config["Data:Root"];
            return string.IsNullOrWhiteSpace(configured)
                ? Path.GetFullPath(Path.Combine(env.ContentRootPath, "..", "..", "data"))
                : Path.GetFullPath(Path.IsPathRooted(configured) ? configured : Path.Combine(env.ContentRootPath, configured));
        }
    }

    /// <summary>Guarda a exportação em data/backups/remoto/{slug}/ (as 10 mais recentes).</summary>
    private async Task<string?> SaveExportFileAsync(JsonObject export, string name, List<string> warnings, CancellationToken ct)
    {
        try
        {
            var safe = new string(name.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-').ToArray());
            var dir = Path.Combine(DataRoot, "backups", "remoto", safe);
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
            await File.WriteAllTextAsync(file, export.ToJsonString(), ct);
            foreach (var old in Directory.GetFiles(dir, "*.json").OrderByDescending(f => f, StringComparer.Ordinal).Skip(BackupFilesKept))
                File.Delete(old);
            return Path.GetRelativePath(DataRoot, file).Replace('\\', '/');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add($"Não foi possível guardar a cópia em arquivo: {ex.Message}");
            return null;
        }
    }

    /// <summary>Baixa do remoto os arquivos de /uploads citados na loja (logo, ícone, fotos…) que faltam no local.</summary>
    private async Task<(int Downloaded, int Existing, int Failed)> DownloadUploadsAsync(string text, List<string> warnings, CancellationToken ct)
    {
        var root = Path.GetFullPath(UploadsRoot);
        var paths = PlatformBackupRules.UploadPaths(text, RemoteRoot);
        if (paths.Count > MaxImages) warnings.Add($"Só os primeiros {MaxImages} arquivos foram baixados.");
        int downloaded = 0, existing = 0, failed = 0;
        using var client = http.CreateClient("remote-backup");
        // 6 por vez: a chamada do painel passa pelo gateway (limite de 100 s por requisição).
        await Parallel.ForEachAsync(paths.Take(MaxImages), new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = ct }, async (rel, token) =>
        {
            var target = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) { Interlocked.Increment(ref failed); return; }
            if (File.Exists(target)) { Interlocked.Increment(ref existing); return; }
            try
            {
                using var resp = await client.GetAsync($"{RemoteRoot}/uploads/{rel}", token);
                if (!resp.IsSuccessStatusCode) { Interlocked.Increment(ref failed); return; }
                var bytes = await resp.Content.ReadAsByteArrayAsync(token);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await File.WriteAllBytesAsync(target, bytes, token);
                Interlocked.Increment(ref downloaded);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
            {
                Interlocked.Increment(ref failed);
                logger.LogWarning(ex, "Backup: arquivo /uploads/{Path} não baixado", rel);
            }
        });
        if (failed > 0) warnings.Add($"{failed} arquivo(s) de imagem não foram baixados (não existem mais no remoto ou falharam).");
        return (downloaded, existing, failed);
    }
}
