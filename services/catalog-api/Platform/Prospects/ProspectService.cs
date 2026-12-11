using Catalog.Api.Data;
using Catalog.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Platform.Prospects;

public sealed record ProspectDto(
    Guid Id,
    string? PlaceId,
    string Source,
    string Name,
    string? Segment,
    string? City,
    string? State,
    string? Address,
    string? Phone,
    string? WhatsApp,
    string? Instagram,
    string? Website,
    string? MapsUrl,
    double? Rating,
    int? RatingCount,
    int Score,
    string Status,
    DateTime? StatusChangedAt,
    int Touches,
    DateTime? LastContactAt,
    string? LastChannel,
    string? FoundVia,
    DateTime? NextActionAt,
    string? LostReason,
    string? DigitalMenu,
    string? DigitalMenuName,
    string? Notes,
    Guid? PlatformStoreId,
    string? PlatformStoreName,
    string Campaign,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? PlaceFetchedAt,
    string? OpeningHours = null,
    double? Latitude = null,
    double? Longitude = null,
    string? GeoSource = null,
    DateTime? OsmEditedAt = null);

/// <summary>Criar (manual) ou editar. Campos nulos no PATCH ficam como estão; "" limpa.</summary>
public sealed record UpsertProspectRequest(
    string? Name,
    string? Segment,
    string? City,
    string? State,
    string? Address,
    string? Phone,
    string? WhatsApp,
    string? Instagram,
    string? Website,
    string? Status,
    string? LostReason,
    string? Notes,
    DateTime? NextActionAt,
    bool? ClearNextAction,
    Guid? PlatformStoreId,
    bool? ClearPlatformStore,
    string? DigitalMenu = null,
    string? DigitalMenuName = null,
    string? FoundVia = null,
    int? Touches = null,
    DateTime? LastContactAt = null,
    string? LastChannel = null,
    bool? AllowDuplicate = null,
    string? OpeningHours = null);

/// <summary>Contato feito agora (canal opcional; null = WhatsApp) e o texto enviado (opcional, vai para o histórico).</summary>
public sealed record TouchProspectRequest(string? Channel, string? Message = null, string? Angle = null);

/// <summary>Anotação no histórico do lead (ex.: o que ele respondeu).</summary>
public sealed record ProspectNoteRequest(string? Text, string? Channel);

public sealed record ProspectHistoryDto(
    long Id,
    Guid ProspectId,
    DateTime At,
    string Kind,
    string? Channel,
    int? Step,
    string? FromStatus,
    string? ToStatus,
    string? Message,
    string? Note,
    string? Angle = null);

/// <param name="Source">Fonte da busca: "osm" (OpenStreetMap, gratuito).</param>
public sealed record ProspectSearchStatusDto(bool Enabled, bool Editable, string Source, int MaxSearchesPerDay, int SearchesLeftToday);

public sealed record ProspectSearchItemDto(PlaceResult Place, int Score, string? WhatsApp, Guid? ProspectId, bool Closed);

public sealed record ProspectSearchDto(string Query, IReadOnlyList<ProspectSearchItemDto> Items, int SearchesLeftToday);

public sealed record ImportProspectsRequest(List<string>? PlaceIds, string? Segment);

public sealed record ImportProspectsResultDto(int Imported, int Skipped, IReadOnlyList<ProspectDto> Prospects);

/// <summary>Leads localizados nesta rodada, sem posição encontrada, quantos ainda faltam e os leads alterados.</summary>
public sealed record LocateProspectsResultDto(int Located, int Failed, int Remaining, IReadOnlyList<ProspectDto> Updated);

/// <summary>Lead do mapa cujo segmento gravado difere do que o mapa indica (a troca é feita pelo Dev, lead a lead).</summary>
public sealed record SegmentSuggestionDto(Guid Id, string Name, string? Current, string Suggested);

/// <summary>Sugestões e quantos leads do mapa o OpenStreetMap não devolveu agora (servidor ocupado ou lugar apagado).</summary>
public sealed record SegmentSuggestionsResultDto(IReadOnlyList<SegmentSuggestionDto> Items, int Checked, int Unavailable);

public interface IProspectService
{
    Task<ServiceResult<IReadOnlyList<ProspectDto>>> ListAsync(CancellationToken ct = default);
    Task<ServiceResult<ProspectDto>> CreateAsync(UpsertProspectRequest body, CancellationToken ct = default);
    Task<ServiceResult<ProspectDto>> UpdateAsync(Guid id, UpsertProspectRequest body, CancellationToken ct = default);
    Task<ServiceResult<object>> DeleteAsync(Guid id, CancellationToken ct = default);
    Task<ServiceResult<ProspectDto>> TouchAsync(Guid id, string? channel = null, string? message = null, string? angle = null, CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<ProspectHistoryDto>>> HistoryAsync(Guid id, CancellationToken ct = default);
    Task<ServiceResult<ProspectHistoryDto>> AddNoteAsync(Guid id, ProspectNoteRequest body, CancellationToken ct = default);
    Task<ServiceResult<IReadOnlyList<ProspectHistoryDto>>> AllHistoryAsync(int? days, CancellationToken ct = default);
    Task<ServiceResult<ProspectDto>> RefreshAsync(Guid id, CancellationToken ct = default);
    ProspectSearchStatusDto SearchStatus();
    Task<ServiceResult<ProspectSearchDto>> SearchAsync(string? query, string? city, string? segment, CancellationToken ct = default);
    Task<ServiceResult<ImportProspectsResultDto>> ImportAsync(ImportProspectsRequest body, CancellationToken ct = default);
    Task<ServiceResult<LocateProspectsResultDto>> LocateAsync(bool retryFailed = false, CancellationToken ct = default);
    Task<ServiceResult<SegmentSuggestionsResultDto>> SegmentSuggestionsAsync(CancellationToken ct = default);
}

/// <summary>
/// Prospecção de lojas para a plataforma (painel Dev). A busca usa o OpenStreetMap (gratuito, sem chave).
/// Tabela <c>prospects</c> só com PostgreSQL;
/// sem banco devolve Conflict. O lead que se cadastra pelo link com <c>utm_campaign=lead-{id}</c>
/// é ligado à loja na leitura da lista.
/// </summary>
public sealed class ProspectService(IServiceProvider services, IPlaceSearch places, TimeProvider clock) : IProspectService
{
    public const string NoDatabase = "A prospecção precisa do PostgreSQL.";
    public const string NotFound = "Lead não encontrado.";
    public const string DuplicatePrefix = "Esta loja já está na lista";
    public const int MaxImport = 100;
    public const string OsmSource = "osm";

    private CatalogDbContext? Db => services.GetService<CatalogDbContext>();
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<ServiceResult<IReadOnlyList<ProspectDto>>> ListAsync(CancellationToken ct = default)
    {
        if (Db is not { } db) return ServiceResult<IReadOnlyList<ProspectDto>>.Conflict(NoDatabase);
        var rows = await db.Prospects.OrderByDescending(p => p.Score).ThenBy(p => p.CreatedAt).ToListAsync(ct);
        var stores = await StoreNamesAsync(db, ct);
        await LinkSignupsAsync(db, rows, stores, ct);
        return ServiceResult<IReadOnlyList<ProspectDto>>.Ok(rows.Select(p => ToDto(p, stores)).ToList());
    }

    public async Task<ServiceResult<ProspectDto>> CreateAsync(UpsertProspectRequest body, CancellationToken ct = default)
    {
        if (Db is not { } db) return ServiceResult<ProspectDto>.Conflict(NoDatabase);
        if (string.IsNullOrWhiteSpace(body.Name)) return ServiceResult<ProspectDto>.Invalid("Informe o nome da loja.");
        var entity = new ProspectEntity { Source = "manual", CreatedAt = Now, UpdatedAt = Now, StatusChangedAt = Now };
        var before = Snapshot.Of(entity);
        var error = Apply(entity, body);
        if (error is not null) return ServiceResult<ProspectDto>.Invalid(error);
        if (body.AllowDuplicate != true)
        {
            // A lista de leads é pequena: compara em memória (nome sem acento, cidade, WhatsApp, Instagram).
            var candidates = await db.Prospects.AsNoTracking()
                .Select(p => new { p.Name, p.City, p.WhatsApp, p.Instagram, p.Status })
                .ToListAsync(ct);
            var dup = candidates.FirstOrDefault(p => ProspectRules.DuplicateReason(entity.Name, entity.City, entity.WhatsApp, entity.Instagram, p.Name, p.City, p.WhatsApp, p.Instagram) is not null);
            if (dup is not null)
                return ServiceResult<ProspectDto>.Conflict($"{DuplicatePrefix}: {dup.Name} ({ProspectRules.DuplicateReason(entity.Name, entity.City, entity.WhatsApp, entity.Instagram, dup.Name, dup.City, dup.WhatsApp, dup.Instagram)}).");
        }
        db.Prospects.Add(entity);
        db.ProspectHistory.Add(new ProspectHistoryEntity { ProspectId = entity.Id, At = Now, Kind = ProspectRules.HistoryCreated, ToStatus = ProspectRules.New, Note = "Adicionado à mão" });
        db.ProspectHistory.AddRange(ChangeEvents(before, entity, body, Now));
        await db.SaveChangesAsync(ct);
        return ServiceResult<ProspectDto>.Created(ToDto(entity, await StoreNamesAsync(db, ct)), $"/api/v1/admin/platform-stores/prospects/{entity.Id}");
    }

    public async Task<ServiceResult<ProspectDto>> UpdateAsync(Guid id, UpsertProspectRequest body, CancellationToken ct = default)
    {
        if (Db is not { } db) return ServiceResult<ProspectDto>.Conflict(NoDatabase);
        var entity = await db.Prospects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (entity is null) return ServiceResult<ProspectDto>.NotFound(NotFound);
        var before = Snapshot.Of(entity);
        var error = Apply(entity, body);
        if (error is not null) return ServiceResult<ProspectDto>.Invalid(error);
        db.ProspectHistory.AddRange(ChangeEvents(before, entity, body, Now));
        entity.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        return ServiceResult<ProspectDto>.Ok(ToDto(entity, await StoreNamesAsync(db, ct)));
    }

    public async Task<ServiceResult<object>> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        if (Db is not { } db) return ServiceResult<object>.Conflict(NoDatabase);
        var entity = await db.Prospects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (entity is null) return ServiceResult<object>.NotFound(NotFound);
        db.Prospects.Remove(entity);
        db.ProspectHistory.RemoveRange(await db.ProspectHistory.Where(h => h.ProspectId == id).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        return ServiceResult<object>.NoContent();
    }

    public async Task<ServiceResult<ProspectDto>> TouchAsync(Guid id, string? channel = null, string? message = null, string? angle = null, CancellationToken ct = default)
    {
        if (Db is not { } db) return ServiceResult<ProspectDto>.Conflict(NoDatabase);
        var ch = ProspectRules.CleanOption(channel, ProspectRules.Channels);
        if (ch is null) return ServiceResult<ProspectDto>.Invalid("Canal inválido.");
        var ang = ProspectRules.CleanOption(angle, ProspectRules.MessageAngles);
        if (ang is null) return ServiceResult<ProspectDto>.Invalid("Abordagem inválida.");
        var entity = await db.Prospects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (entity is null) return ServiceResult<ProspectDto>.NotFound(NotFound);
        var outcome = ProspectRules.Touch(entity.Status, entity.Touches, Now);
        if (outcome is null) return ServiceResult<ProspectDto>.Invalid("Este lead pediu para não ser contatado.");
        if (outcome.Status != entity.Status) entity.StatusChangedAt = Now;
        db.ProspectHistory.Add(new ProspectHistoryEntity
        {
            ProspectId = entity.Id,
            At = Now,
            Kind = ProspectRules.HistoryContact,
            Channel = ch.Length == 0 ? "whatsapp" : ch,
            Step = outcome.Touches,
            FromStatus = outcome.Status != entity.Status ? entity.Status : null,
            ToStatus = outcome.Status != entity.Status ? outcome.Status : null,
            Message = message is null ? null : Clip(message, 2000),
            Angle = ang.Length == 0 ? null : ang,
            Note = entity.Status is ProspectRules.Lost or ProspectRules.OtherSystem ? "Retomada" : null,
        });
        entity.Status = outcome.Status;
        entity.Touches = outcome.Touches;
        entity.NextActionAt = outcome.NextActionAt;
        entity.LastContactAt = Now;
        entity.LastChannel = ch.Length == 0 ? "whatsapp" : ch;
        entity.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        return ServiceResult<ProspectDto>.Ok(ToDto(entity, await StoreNamesAsync(db, ct)));
    }

    public async Task<ServiceResult<IReadOnlyList<ProspectHistoryDto>>> HistoryAsync(Guid id, CancellationToken ct = default)
    {
        if (Db is not { } db) return ServiceResult<IReadOnlyList<ProspectHistoryDto>>.Conflict(NoDatabase);
        if (!await db.Prospects.AnyAsync(p => p.Id == id, ct)) return ServiceResult<IReadOnlyList<ProspectHistoryDto>>.NotFound(NotFound);
        var rows = await db.ProspectHistory.AsNoTracking().Where(h => h.ProspectId == id)
            .OrderByDescending(h => h.At).ThenByDescending(h => h.Id).Take(500).ToListAsync(ct);
        return ServiceResult<IReadOnlyList<ProspectHistoryDto>>.Ok(rows.Select(ToDto).ToList());
    }

    public async Task<ServiceResult<ProspectHistoryDto>> AddNoteAsync(Guid id, ProspectNoteRequest body, CancellationToken ct = default)
    {
        if (Db is not { } db) return ServiceResult<ProspectHistoryDto>.Conflict(NoDatabase);
        var text = Clip(body.Text ?? "", 500);
        if (text is null) return ServiceResult<ProspectHistoryDto>.Invalid("Escreva a anotação.");
        var ch = ProspectRules.CleanOption(body.Channel, ProspectRules.Channels);
        if (ch is null) return ServiceResult<ProspectHistoryDto>.Invalid("Canal inválido.");
        var entity = await db.Prospects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (entity is null) return ServiceResult<ProspectHistoryDto>.NotFound(NotFound);
        var row = new ProspectHistoryEntity { ProspectId = id, At = Now, Kind = ProspectRules.HistoryNote, Channel = ch.Length == 0 ? null : ch, Note = text };
        db.ProspectHistory.Add(row);
        entity.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        return ServiceResult<ProspectHistoryDto>.Ok(ToDto(row));
    }

    public const int MaxHistoryRows = 20_000;

    /// <summary>Contatos e mudanças de situação de todos os leads nos últimos N dias (1–730, padrão 365), para as taxas por toque e canal.</summary>
    public async Task<ServiceResult<IReadOnlyList<ProspectHistoryDto>>> AllHistoryAsync(int? days, CancellationToken ct = default)
    {
        if (Db is not { } db) return ServiceResult<IReadOnlyList<ProspectHistoryDto>>.Conflict(NoDatabase);
        var since = Now.AddDays(-Math.Clamp(days ?? 365, 1, 730));
        var rows = await db.ProspectHistory.AsNoTracking()
            .Where(h => h.At >= since && h.Kind != ProspectRules.HistoryNote)
            .OrderByDescending(h => h.At).Take(MaxHistoryRows)
            // Sem o texto das mensagens: a análise não precisa dele.
            .Select(h => new ProspectHistoryEntity { Id = h.Id, ProspectId = h.ProspectId, At = h.At, Kind = h.Kind, Channel = h.Channel, Step = h.Step, FromStatus = h.FromStatus, ToStatus = h.ToStatus, Note = h.Kind == ProspectRules.HistoryContact ? h.Note : null, Angle = h.Angle })
            .ToListAsync(ct);
        return ServiceResult<IReadOnlyList<ProspectHistoryDto>>.Ok(rows.OrderBy(h => h.At).ThenBy(h => h.Id).Select(ToDto).ToList());
    }

    /// <summary>Estado do lead antes de uma edição (para registrar o que mudou).</summary>
    public sealed record Snapshot(string Status, int Touches, DateTime? LastContactAt)
    {
        public static Snapshot Of(ProspectEntity e) => new(e.Status, e.Touches, e.LastContactAt);
    }

    /// <summary>
    /// Eventos do histórico para uma edição: contatos anteriores informados à mão (na data do último contato)
    /// e mudança de situação (com motivo da perda, retomada ou horário da chamada).
    /// </summary>
    public static List<ProspectHistoryEntity> ChangeEvents(Snapshot before, ProspectEntity after, UpsertProspectRequest body, DateTime now)
    {
        var list = new List<ProspectHistoryEntity>();
        if (body.Touches is > 0 && after.LastContactAt is { } last && (after.Touches != before.Touches || last != before.LastContactAt))
            list.Add(new ProspectHistoryEntity
            {
                ProspectId = after.Id, At = last, Kind = ProspectRules.HistoryPast, Channel = after.LastChannel, Step = after.Touches,
                Note = after.Touches == 1 ? "Contato feito antes de entrar na lista" : $"{after.Touches} contatos feitos antes de entrar na lista",
            });
        if (after.Status != before.Status)
            list.Add(new ProspectHistoryEntity
            {
                ProspectId = after.Id, At = now, Kind = ProspectRules.HistoryStatus, FromStatus = before.Status, ToStatus = after.Status,
                Note = StatusNote(after),
            });
        return list;
    }

    private static string? StatusNote(ProspectEntity e)
    {
        static string Sp(DateTime utc, string format) => utc.AddHours(-3).ToString(format, System.Globalization.CultureInfo.InvariantCulture);
        return e.Status switch
        {
            ProspectRules.Lost or ProspectRules.OtherSystem => string.Join(" · ", new[] { e.LostReason, e.NextActionAt is { } n ? "retomar em " + Sp(n, "dd/MM/yyyy") : null }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } t ? t : null,
            ProspectRules.Scheduled when e.NextActionAt is { } n => "Chamada em " + Sp(n, "dd/MM HH:mm"),
            _ => null,
        };
    }

    private static ProspectHistoryDto ToDto(ProspectHistoryEntity h) =>
        new(h.Id, h.ProspectId, h.At, h.Kind, h.Channel, h.Step, h.FromStatus, h.ToStatus, h.Message, h.Note, h.Angle);

    public async Task<ServiceResult<ProspectDto>> RefreshAsync(Guid id, CancellationToken ct = default)
    {
        if (Db is not { } db) return ServiceResult<ProspectDto>.Conflict(NoDatabase);
        var entity = await db.Prospects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (entity is null) return ServiceResult<ProspectDto>.NotFound(NotFound);
        if (!OsmPlacesClient.IsValidPlaceId(entity.PlaceId)) return ServiceResult<ProspectDto>.Invalid("Este lead não veio da busca.");
        var place = await places.GetAsync(entity.PlaceId!, ct);
        if (place is null) return ServiceResult<ProspectDto>.Conflict("O OpenStreetMap não devolveu este lugar agora. Tente de novo em alguns minutos.");
        ApplyPlace(entity, place);
        entity.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        return ServiceResult<ProspectDto>.Ok(ToDto(entity, await StoreNamesAsync(db, ct)));
    }

    public ProspectSearchStatusDto SearchStatus() =>
        new(true, Db is not null, OsmSource, places.MaxSearchesPerDay, places.SearchesLeftToday());

    public async Task<ServiceResult<ProspectSearchDto>> SearchAsync(string? query, string? city, string? segment, CancellationToken ct = default)
    {
        var seg = NormalizeSegment(segment);
        var label = BuildQuery(query, city, seg);
        if (label is null) return ServiceResult<ProspectSearchDto>.Invalid("Informe a cidade (ex.: Ribeirão Preto SP).");
        var (cityName, uf) = OsmPlacesClient.ParseCity(city, null);

        var outcome = await places.SearchAsync(new PlaceSearchRequest(cityName, uf, seg, query), ct);
        if (outcome.Error is not null && outcome.Places.Count == 0)
            return ServiceResult<ProspectSearchDto>.Conflict(outcome.Error);

        var ids = outcome.Places.Select(p => p.PlaceId).ToList();
        var existing = Db is { } db
            ? await db.Prospects.AsNoTracking().Where(p => p.PlaceId != null && ids.Contains(p.PlaceId))
                .ToDictionaryAsync(p => p.PlaceId!, p => p.Id, ct)
            : new Dictionary<string, Guid>();
        // Leads já cadastrados à mão com o mesmo nome na mesma cidade também contam como "já na lista".
        var byName = Db is { } db2
            ? (await db2.Prospects.AsNoTracking().Select(p => new { p.Id, p.Name, p.City }).ToListAsync(ct))
                .GroupBy(p => NameKey(p.Name, p.City)).ToDictionary(g => g.Key, g => g.First().Id)
            : [];

        var items = outcome.Places
            .Select(p =>
            {
                var hint = seg ?? p.SegmentHint;
                Guid? pid = existing.TryGetValue(p.PlaceId, out var a) ? a : byName.TryGetValue(NameKey(p.Name, p.City), out var b) ? b : null;
                return new ProspectSearchItemDto(p, ProspectRules.Score(hint, null, null, p.Phone, p.Website), ProspectRules.NormalizeWhatsApp(p.Phone), pid, false);
            })
            .OrderByDescending(i => i.Score)
            .ThenByDescending(i => i.Place.Phone is not null || i.Place.Instagram is not null)
            .ToList();
        return ServiceResult<ProspectSearchDto>.Ok(new ProspectSearchDto(label, items, outcome.SearchesLeftToday));
    }

    private static string NameKey(string name, string? city) =>
        (name.Trim().ToLowerInvariant() + "|" + (city ?? "").Trim().ToLowerInvariant());

    public async Task<ServiceResult<ImportProspectsResultDto>> ImportAsync(ImportProspectsRequest body, CancellationToken ct = default)
    {
        if (Db is not { } db) return ServiceResult<ImportProspectsResultDto>.Conflict(NoDatabase);
        var ids = (body.PlaceIds ?? []).Where(OsmPlacesClient.IsValidPlaceId).Distinct().ToList();
        if (ids.Count == 0) return ServiceResult<ImportProspectsResultDto>.Invalid("Escolha ao menos um resultado.");
        if (ids.Count > MaxImport) return ServiceResult<ImportProspectsResultDto>.Invalid($"Importe até {MaxImport} de cada vez.");
        var seg = NormalizeSegment(body.Segment);

        var already = await db.Prospects.AsNoTracking().Where(p => p.PlaceId != null && ids.Contains(p.PlaceId))
            .Select(p => p.PlaceId!).ToListAsync(ct);
        var created = new List<ProspectEntity>();
        var skipped = already.Count;
        foreach (var placeId in ids.Except(already))
        {
            // Os dados vêm da busca pelo id (nunca do navegador).
            var place = await places.GetAsync(placeId, ct);
            if (place is null)
            {
                skipped++;
                continue;
            }
            var entity = new ProspectEntity { Source = OsmSource, FoundVia = "busca", StatusChangedAt = Now, PlaceId = place.PlaceId, Segment = ProspectRules.ImportSegment(seg, NormalizeSegment(place.SegmentHint)), CreatedAt = Now, UpdatedAt = Now };
            ApplyPlace(entity, place);
            created.Add(entity);
        }
        db.Prospects.AddRange(created);
        db.ProspectHistory.AddRange(created.Select(e => new ProspectHistoryEntity { ProspectId = e.Id, At = Now, Kind = ProspectRules.HistoryCreated, ToStatus = ProspectRules.New, Note = "Importado da busca (OpenStreetMap)" }));
        await db.SaveChangesAsync(ct);
        var stores = await StoreNamesAsync(db, ct);
        return ServiceResult<ImportProspectsResultDto>.Ok(new ImportProspectsResultDto(created.Count, skipped, created.Select(e => ToDto(e, stores)).ToList()));
    }

    /// <summary>Leads do mapa por rodada (uma consulta Overpass só).</summary>
    public const int LocateMapBatch = 60;
    /// <summary>Leads por endereço por rodada (geocodificadores gratuitos: ~1 por segundo).</summary>
    public const int LocateTextBatch = 6;
    /// <summary>Leads só com a cidade por rodada (o centro da cidade fica em cache: uma consulta por cidade).</summary>
    public const int LocateCityBatch = 200;
    /// <summary>Pausa entre consultas de endereço (política do Nominatim: 1 por segundo; acima disso ele recusa com 429/629).</summary>
    public static TimeSpan AddressGeocodeGap { get; set; } = TimeSpan.FromMilliseconds(1100);

    /// <summary>
    /// Localiza leads ainda sem posição: os do mapa pela posição no OpenStreetMap (em lote) e os demais pelo
    /// endereço ou, sem ele, pela cidade (GeoService, gratuito). Uma rodada por chamada; o painel chama de novo
    /// enquanto faltar. Sem posição encontrada fica "falhou" (não tenta de novo até o endereço mudar ou o Dev pedir
    /// <paramref name="retryFailed"/>, que devolve os "falhou" à fila antes da rodada).
    /// </summary>
    public async Task<ServiceResult<LocateProspectsResultDto>> LocateAsync(bool retryFailed = false, CancellationToken ct = default)
    {
        if (Db is not { } db) return ServiceResult<LocateProspectsResultDto>.Conflict(NoDatabase);
        if (retryFailed)
        {
            var failedBefore = await db.Prospects.Where(p => p.GeoSource == ProspectRules.GeoFailed).ToListAsync(ct);
            foreach (var p in failedBefore) p.GeoSource = null;
            if (failedBefore.Count > 0) await db.SaveChangesAsync(ct);
        }
        var pending = await db.Prospects
            .Where(p => p.Latitude == null && p.GeoSource == null && p.Status != ProspectRules.DoNotContact)
            .OrderByDescending(p => p.Score).ThenBy(p => p.CreatedAt)
            .ToListAsync(ct);
        var updated = new List<ProspectEntity>();
        var failed = 0;

        var fromMap = pending.Where(p => OsmPlacesClient.IsValidPlaceId(p.PlaceId)).Take(LocateMapBatch).ToList();
        if (fromMap.Count > 0)
        {
            var points = await places.GetCoordinatesAsync(fromMap.Select(p => p.PlaceId!).ToList(), ct);
            foreach (var p in fromMap)
            {
                if (!points.TryGetValue(p.PlaceId!, out var pt) || !ProspectRules.IsInBrazil(pt.Lat, pt.Lon)) continue;
                p.Latitude = pt.Lat;
                p.Longitude = pt.Lon;
                p.GeoSource = ProspectRules.GeoMap;
                p.OsmEditedAt = pt.EditedAt ?? p.OsmEditedAt;
                updated.Add(p);
            }
        }

        // Os que o mapa não devolveu (ou criados à mão): pelo endereço (1 por segundo); sem endereço ou sem
        // resultado, pelo centro da cidade (Open-Meteo, em cache).
        var geo = services.GetService<GeoService>();
        var rest = geo is null ? [] : pending.Where(p => p.Latitude == null).ToList();
        var byAddress = rest.Where(p => !string.IsNullOrWhiteSpace(p.Address)).Take(LocateTextBatch).ToList();
        var byCity = rest.Where(p => string.IsNullOrWhiteSpace(p.Address)).Take(LocateCityBatch).ToList();
        var first = true;
        foreach (var p in byAddress.Concat(byCity))
        {
            (double Lat, double Lon, string Source)? found = null;
            if (!string.IsNullOrWhiteSpace(p.Address))
            {
                if (!first) await Task.Delay(AddressGeocodeGap, ct);
                first = false;
                found = await GeocodeAsync(geo!, ProspectRules.GeocodeQuery(p.Address, p.City, p.State), ct);
            }
            if (found is null && !string.IsNullOrWhiteSpace(p.City))
                found = await CityAsync(geo!, p.City!, p.State, ct);
            if (found is { } hit)
            {
                p.Latitude = hit.Lat;
                p.Longitude = hit.Lon;
                p.GeoSource = hit.Source;
            }
            else
            {
                p.GeoSource = ProspectRules.GeoFailed;
                failed++;
            }
            updated.Add(p);
        }

        if (updated.Count > 0) await db.SaveChangesAsync(ct);
        var remaining = pending.Count(p => p.Latitude == null && p.GeoSource == null);
        var stores = await StoreNamesAsync(db, ct);
        return ServiceResult<LocateProspectsResultDto>.Ok(new LocateProspectsResultDto(
            updated.Count(p => p.Latitude is not null), failed, remaining, updated.Select(p => ToDto(p, stores)).ToList()));
    }

    /// <summary>Leads do mapa conferidos por revisão (consultas Overpass de até <see cref="LocateMapBatch"/>).</summary>
    public const int MaxSegmentReview = 600;

    /// <summary>
    /// Confere o segmento dos leads do mapa com o que o OpenStreetMap indica (nome e etiquetas) e devolve só os que
    /// mudariam pela mesma regra da importação (<see cref="ProspectRules.ImportSegment"/>). Não altera nada:
    /// o Dev escolhe quais trocar (PATCH de cada lead, com histórico normal).
    /// </summary>
    public async Task<ServiceResult<SegmentSuggestionsResultDto>> SegmentSuggestionsAsync(CancellationToken ct = default)
    {
        if (Db is not { } db) return ServiceResult<SegmentSuggestionsResultDto>.Conflict(NoDatabase);
        var rows = (await db.Prospects.AsNoTracking()
                .Where(p => p.PlaceId != null && p.Status != ProspectRules.DoNotContact)
                .OrderByDescending(p => p.Score).ThenBy(p => p.CreatedAt)
                .Select(p => new { p.Id, p.Name, p.Segment, p.PlaceId })
                .ToListAsync(ct))
            .Where(p => OsmPlacesClient.IsValidPlaceId(p.PlaceId))
            .Take(MaxSegmentReview)
            .ToList();
        var items = new List<SegmentSuggestionDto>();
        var unavailable = 0;
        foreach (var chunk in rows.Chunk(LocateMapBatch))
        {
            var points = await places.GetCoordinatesAsync(chunk.Select(p => p.PlaceId!).ToList(), ct);
            foreach (var p in chunk)
            {
                if (!points.TryGetValue(p.PlaceId!, out var pt))
                {
                    unavailable++;
                    continue;
                }
                var suggested = ProspectRules.ImportSegment(p.Segment, NormalizeSegment(pt.SegmentHint));
                if (suggested is not null && suggested != p.Segment) items.Add(new SegmentSuggestionDto(p.Id, p.Name, p.Segment, suggested));
            }
        }
        return ServiceResult<SegmentSuggestionsResultDto>.Ok(new SegmentSuggestionsResultDto(items, rows.Count, unavailable));
    }

    private static async Task<(double Lat, double Lon, string Source)?> CityAsync(GeoService geo, string city, string? uf, CancellationToken ct)
    {
        try
        {
            var hit = await geo.GeocodeCityAsync(city, uf, ct);
            return hit is not null && ProspectRules.IsInBrazil(hit.Latitude, hit.Longitude) ? (hit.Latitude, hit.Longitude, ProspectRules.GeoCity) : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private static async Task<(double Lat, double Lon, string Source)?> GeocodeAsync(GeoService geo, (string Query, string Source)? query, CancellationToken ct)
    {
        if (query is not { } q) return null;
        try
        {
            var hit = await geo.GeocodeAsync(q.Query, ct);
            return hit is not null && ProspectRules.IsInBrazil(hit.Latitude, hit.Longitude) ? (hit.Latitude, hit.Longitude, q.Source) : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    // ---------------------------------------------------------------------------------------

    public static string? BuildQuery(string? query, string? city, string? segment)
    {
        var what = (query ?? "").Trim();
        if (what.Length == 0) what = segment is not null ? SegmentSearchTerm(segment) : "comida";
        var where = (city ?? "").Trim();
        if (what.Length < 2 || where.Length < 2) return null;
        var text = $"{what} em {where}";
        return text.Length > 120 ? text[..120] : text;
    }

    internal static string SegmentSearchTerm(string segment) => segment switch
    {
        "acai" => "açaí",
        "acougue" => "açougue",
        "gas" => "gás e água",
        "marmitaria" => "marmitaria",
        "salgaderia" => "salgados",
        "japones" => "comida japonesa",
        "pastelaria" => "pastelaria",
        "esfiharia" => "esfiharia",
        "adega" => "adega",
        "padaria" => "padaria",
        _ => segment,
    };

    public static string? NormalizeSegment(string? segment)
    {
        if (string.IsNullOrWhiteSpace(segment)) return null;
        var key = SegmentPalettes.Normalize(segment);
        return StoreProvisioningService.Segments.Contains(key) ? key : null;
    }

    private void ApplyPlace(ProspectEntity e, PlaceResult place)
    {
        e.Name = place.Name;
        e.Address = place.Address;
        e.City = place.City ?? e.City;
        e.State = place.State ?? e.State;
        e.Phone = place.Phone ?? e.Phone;
        e.WhatsApp = ProspectRules.NormalizeWhatsApp(place.Phone) ?? e.WhatsApp;
        e.Website = place.Website ?? e.Website;
        e.MapsUrl = place.MapsUrl;
        e.Instagram = place.Instagram ?? e.Instagram;
        // Horário do mapa no campo próprio (sem apagar o que o Dev já informou); fora do formato aceito, vai para as observações.
        if (OpeningHours.Normalize(place.OpeningHours) is { Length: > 0 } hours) e.OpeningHours ??= hours;
        else if (e.Notes is null && place.OpeningHours is not null) e.Notes = "Horário (OpenStreetMap): " + place.OpeningHours;
        if (place.Latitude is { } lat && place.Longitude is { } lon && ProspectRules.IsInBrazil(lat, lon))
        {
            e.Latitude = lat;
            e.Longitude = lon;
            e.GeoSource = ProspectRules.GeoMap;
        }
        if (place.EditedAt is { } edited) e.OsmEditedAt = edited;
        e.PlaceFetchedAt = Now;
        e.Score = ProspectRules.Score(e.Segment, e.Rating, e.RatingCount, e.WhatsApp ?? e.Phone, e.Website);
    }

    /// <summary>Aplica o pedido ao lead; devolve a mensagem de erro ou null.</summary>
    internal string? Apply(ProspectEntity e, UpsertProspectRequest b)
    {
        var placeBefore = (e.Address, e.City, e.State);
        if (b.Name is not null)
        {
            var name = b.Name.Trim();
            if (name.Length is 0 or > 150) return "Nome: de 1 a 150 caracteres.";
            e.Name = name;
        }
        if (b.Segment is not null)
        {
            if (b.Segment.Trim().Length == 0) e.Segment = null;
            else e.Segment = NormalizeSegment(b.Segment);
            if (b.Segment.Trim().Length > 0 && e.Segment is null) return "Segmento inválido.";
        }
        if (b.City is not null) e.City = Clip(b.City, 80);
        if (b.State is not null)
        {
            var uf = b.State.Trim().ToUpperInvariant();
            if (uf.Length is not (0 or 2)) return "UF: use a sigla com 2 letras.";
            e.State = uf.Length == 0 ? null : uf;
        }
        if (b.Address is not null) e.Address = Clip(b.Address, 250);
        if (b.Phone is not null) e.Phone = Clip(b.Phone, 30);
        if (b.WhatsApp is not null)
        {
            if (b.WhatsApp.Trim().Length == 0) e.WhatsApp = null;
            else e.WhatsApp = ProspectRules.NormalizeWhatsApp(b.WhatsApp);
            if (b.WhatsApp.Trim().Length > 0 && e.WhatsApp is null) return "WhatsApp: informe um celular com DDD (ex.: 19 99999-8888).";
        }
        else if (b.Phone is not null && e.WhatsApp is null)
            e.WhatsApp = ProspectRules.NormalizeWhatsApp(b.Phone);
        if (b.Instagram is not null)
        {
            if (b.Instagram.Trim().Length == 0) e.Instagram = null;
            else e.Instagram = ProspectRules.NormalizeInstagram(b.Instagram);
            if (b.Instagram.Trim().Length > 0 && e.Instagram is null) return "Instagram: informe o @ ou o endereço do perfil.";
        }
        if (b.Website is not null)
        {
            var site = b.Website.Trim();
            if (site.Length > 0 && !(Uri.TryCreate(site.Contains("://") ? site : "https://" + site, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"))
                return "Site: endereço inválido.";
            e.Website = site.Length == 0 ? null : Clip(site, 300);
        }
        if (b.Status is not null)
        {
            if (!ProspectRules.IsValidStatus(b.Status)) return "Situação inválida.";
            var status = b.Status == ProspectRules.Lost && (b.LostReason ?? e.LostReason) == ProspectRules.LostReasonOtherSystem
                ? ProspectRules.OtherSystem // "perdido porque já usa outro sistema" fica na categoria própria
                : b.Status;
            if (status != e.Status)
            {
                e.NextActionAt = ProspectRules.NextActionForStatus(status, b.NextActionAt, Now);
                e.StatusChangedAt = Now;
            }
            e.Status = status;
        }
        if (b.LostReason is not null) e.LostReason = Clip(b.LostReason, 200);
        if (b.DigitalMenu is not null)
        {
            var answer = b.DigitalMenu.Trim().ToLowerInvariant();
            if (answer.Length > 0 && !ProspectRules.DigitalMenuAnswers.Contains(answer)) return "Cardápio digital: responda sim, não ou não sei.";
            e.DigitalMenu = answer.Length == 0 ? null : answer;
            if (e.DigitalMenu != "sim") e.DigitalMenuName = null;
        }
        if (b.DigitalMenuName is not null && e.DigitalMenu == "sim") e.DigitalMenuName = ProspectRules.CleanDigitalMenuName(b.DigitalMenuName);
        if (b.FoundVia is not null)
        {
            var via = ProspectRules.CleanOption(b.FoundVia, ProspectRules.FoundViaOptions);
            if (via is null) return "Onde encontrou: opção inválida.";
            e.FoundVia = via.Length == 0 ? null : via;
        }
        if (b.OpeningHours is not null)
        {
            var hours = OpeningHours.Normalize(b.OpeningHours);
            if (hours is null) return "Horário de funcionamento inválido (ex.: Mo-Fr 11:00-15:00,18:00-23:00; Sa 18:00-23:00).";
            e.OpeningHours = hours.Length == 0 ? null : hours;
        }
        if (b.Notes is not null) e.Notes = Clip(b.Notes, 2000);
        if (b.ClearNextAction == true) e.NextActionAt = null;
        else if (b.NextActionAt is { } next) e.NextActionAt = DateTime.SpecifyKind(next, DateTimeKind.Utc);
        if (b.Touches is { } touches)
        {
            // Contato já feito por conta própria (lead achado e abordado fora da lista).
            if (touches < 0 || touches > ProspectRules.MaxTouches) return $"Contatos feitos: de 0 a {ProspectRules.MaxTouches}.";
            var channel = ProspectRules.CleanOption(b.LastChannel, ProspectRules.Channels);
            if (channel is null) return "Canal do contato inválido.";
            if (touches == 0)
            {
                e.Touches = 0;
                e.LastContactAt = null;
                e.LastChannel = null;
            }
            else
            {
                var at = b.LastContactAt is { } when ? DateTime.SpecifyKind(when, DateTimeKind.Utc) : Now;
                if (at > Now.AddHours(1)) return "Data do contato no futuro.";
                if (at < Now.AddYears(-1)) return "Data do contato: até 1 ano atrás.";
                var explicitNext = b.ClearNextAction == true || b.NextActionAt is not null;
                var outcome = ProspectRules.PastContact(e.Status, touches, at, e.NextActionAt, explicitNext);
                if (outcome.Status != e.Status) e.StatusChangedAt = Now;
                e.Status = outcome.Status;
                e.Touches = outcome.Touches;
                e.NextActionAt = outcome.NextActionAt;
                e.LastContactAt = at;
                e.LastChannel = channel.Length == 0 ? e.LastChannel ?? "whatsapp" : channel;
            }
        }
        if (b.ClearPlatformStore == true) e.PlatformStoreId = null;
        else if (b.PlatformStoreId is { } storeId) e.PlatformStoreId = storeId;

        e.Score = ProspectRules.Score(e.Segment, e.Rating, e.RatingCount, e.WhatsApp ?? e.Phone, e.Website);
        // Endereço mudou: a posição calculada por ele (ou a tentativa que falhou) é refeita em "Localizar leads".
        // A do mapa (OpenStreetMap) é o ponto do próprio estabelecimento e fica.
        if (placeBefore != (e.Address, e.City, e.State) && e.GeoSource != ProspectRules.GeoMap)
        {
            e.Latitude = null;
            e.Longitude = null;
            e.GeoSource = null;
        }
        return null;
    }

    private static string? Clip(string value, int max)
    {
        var v = value.Trim();
        return v.Length == 0 ? null : v.Length <= max ? v : v[..max];
    }

    private static async Task<Dictionary<Guid, (string Name, string? Campaign)>> StoreNamesAsync(CatalogDbContext db, CancellationToken ct)
    {
        try
        {
            // platform_stores não tem RLS: dá para ler sem loja no contexto.
            return await db.PlatformStores.AsNoTracking()
                .Where(p => p.DeletedAt == null)
                .Select(p => new { p.Id, p.Name, p.SignupUtmCampaign })
                .ToDictionaryAsync(p => p.Id, p => (p.Name, p.SignupUtmCampaign), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return [];
        }
    }

    /// <summary>Loja cadastrada pelo link do lead (utm_campaign=lead-{id}) → vincula e marca "teste".</summary>
    private async Task LinkSignupsAsync(CatalogDbContext db, List<ProspectEntity> rows, Dictionary<Guid, (string Name, string? Campaign)> stores, CancellationToken ct)
    {
        var byProspect = stores
            .Select(s => (StoreId: s.Key, ProspectId: ProspectRules.ProspectIdFromCampaign(s.Value.Campaign)))
            .Where(x => x.ProspectId is not null)
            .GroupBy(x => x.ProspectId!.Value)
            .ToDictionary(g => g.Key, g => g.First().StoreId);
        if (byProspect.Count == 0) return;
        var changed = false;
        foreach (var p in rows)
        {
            if (p.PlatformStoreId is not null || !byProspect.TryGetValue(p.Id, out var storeId)) continue;
            p.PlatformStoreId = storeId;
            if (p.Status is ProspectRules.New or ProspectRules.Contacted or ProspectRules.Replied or ProspectRules.Scheduled or ProspectRules.OtherSystem)
            {
                db.ProspectHistory.Add(new ProspectHistoryEntity { ProspectId = p.Id, At = Now, Kind = ProspectRules.HistoryStatus, FromStatus = p.Status, ToStatus = ProspectRules.Trial, Note = "Loja cadastrada pelo link do lead" });
                p.Status = ProspectRules.Trial;
                p.StatusChangedAt = Now;
                p.NextActionAt = Now.AddDays(1);
            }
            p.UpdatedAt = Now;
            changed = true;
        }
        if (changed) await db.SaveChangesAsync(ct);
    }

    private static ProspectDto ToDto(ProspectEntity p, Dictionary<Guid, (string Name, string? Campaign)> stores) => new(
        p.Id, p.PlaceId, p.Source, p.Name, p.Segment, p.City, p.State, p.Address, p.Phone, p.WhatsApp, p.Instagram,
        p.Website, p.MapsUrl, p.Rating, p.RatingCount, p.Score, p.Status, p.StatusChangedAt ?? p.CreatedAt, p.Touches, p.LastContactAt, p.LastChannel, p.FoundVia, p.NextActionAt,
        p.LostReason, p.DigitalMenu, p.DigitalMenuName, p.Notes, p.PlatformStoreId,
        p.PlatformStoreId is { } sid && stores.TryGetValue(sid, out var s) ? s.Name : null,
        ProspectRules.CampaignFor(p.Id), p.CreatedAt, p.UpdatedAt, p.PlaceFetchedAt, p.OpeningHours, p.Latitude, p.Longitude, p.GeoSource, p.OsmEditedAt);
}
