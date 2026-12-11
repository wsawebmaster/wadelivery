using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;

namespace Catalog.Api.Platform.Prospects;

/// <summary>Estabelecimento encontrado na busca (só os campos usados na prospecção).</summary>
public sealed record PlaceResult(
    string PlaceId,
    string Name,
    string? Address,
    string? City,
    string? State,
    string? Phone,
    string? Website,
    string? MapsUrl,
    string? Instagram,
    string? SegmentHint,
    string? OpeningHours,
    double? Latitude = null,
    double? Longitude = null,
    DateTime? EditedAt = null);

/// <summary>Posição de um lugar do mapa, a data da última edição dele no OpenStreetMap e o segmento que o mapa indica.</summary>
public readonly record struct PlacePoint(double Lat, double Lon, DateTime? EditedAt, string? SegmentHint = null);

/// <summary>Busca por cidade (com UF opcional), segmento e/ou termo no nome.</summary>
public sealed record PlaceSearchRequest(string City, string? State, string? Segment, string? Term);

public sealed record PlacesSearchOutcome(IReadOnlyList<PlaceResult> Places, string? Error, int SearchesLeftToday);

public interface IPlaceSearch
{
    int MaxSearchesPerDay { get; }
    int SearchesLeftToday();
    Task<PlacesSearchOutcome> SearchAsync(PlaceSearchRequest request, CancellationToken ct);
    Task<PlaceResult?> GetAsync(string placeId, CancellationToken ct);

    /// <summary>Posição de vários lugares numa consulta só (leads importados antes de a posição ser guardada).</summary>
    Task<IReadOnlyDictionary<string, PlacePoint>> GetCoordinatesAsync(IReadOnlyList<string> placeIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, PlacePoint>>(new Dictionary<string, PlacePoint>());
}

/// <summary>
/// Busca gratuita de estabelecimentos no OpenStreetMap pela Overpass API: sem chave, sem cadastro e sem
/// cobrança. Tenta os servidores públicos em ordem (o principal vive lotado) e guarda as buscas por 6 h.
/// O limite diário (<c>Prospecting:MaxSearchesPerDay</c>, padrão 100) é só boa educação com os servidores.
/// Dados © colaboradores do OpenStreetMap (licença ODbL): a página mostra o crédito.
/// </summary>
public sealed partial class OsmPlacesClient : IPlaceSearch
{
    public const string HttpClientName = "overpass";
    public const int DefaultMaxSearchesPerDay = 100;
    public const int MaxResults = 300;

    public static readonly IReadOnlyList<string> DefaultEndpoints =
    [
        "https://overpass-api.de/api/interpreter",
        "https://maps.mail.ru/osm/tools/overpass/api/interpreter",
        "https://overpass.private.coffee/api/interpreter",
    ];

    private static readonly TimeSpan SearchTtl = TimeSpan.FromHours(6);
    private static readonly TimeSpan PlaceTtl = TimeSpan.FromHours(24);
    /// <summary>Tempo máximo por servidor antes de tentar o próximo.</summary>
    public static TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(45);
    /// <summary>Pausa antes da segunda rodada de tentativas.</summary>
    public static TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(8);

    private static readonly HashSet<string> Ufs = new(
        ["AC", "AL", "AP", "AM", "BA", "CE", "DF", "ES", "GO", "MA", "MT", "MS", "MG", "PA", "PB", "PR", "PE", "PI", "RJ", "RN", "RS", "RO", "RR", "SC", "SP", "SE", "TO"],
        StringComparer.Ordinal);

    private readonly IHttpClientFactory _http;
    private readonly IMemoryCache _cache;
    private readonly TimeProvider _clock;
    private readonly IReadOnlyList<string> _endpoints;
    private readonly object _gate = new();
    private DateOnly _day;
    private int _used;

    public OsmPlacesClient(IHttpClientFactory http, IMemoryCache cache, IConfiguration config, TimeProvider clock)
    {
        _http = http;
        _cache = cache;
        _clock = clock;
        MaxSearchesPerDay = int.TryParse(config["Prospecting:MaxSearchesPerDay"], out var max) && max > 0 ? max : DefaultMaxSearchesPerDay;
        var urls = (config["Prospecting:OverpassUrls"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(u => u.StartsWith("https://", StringComparison.Ordinal))
            .ToList();
        _endpoints = urls.Count > 0 ? urls : DefaultEndpoints;
    }

    public int MaxSearchesPerDay { get; }

    public int SearchesLeftToday()
    {
        lock (_gate)
        {
            ResetIfNewDay();
            return Math.Max(0, MaxSearchesPerDay - _used);
        }
    }

    public async Task<PlacesSearchOutcome> SearchAsync(PlaceSearchRequest request, CancellationToken ct)
    {
        var query = BuildSearchQuery(request);
        if (query is null) return new([], "Informe a cidade (ex.: Ribeirão Preto SP).", SearchesLeftToday());

        var cacheKey = "osm:search:" + query;
        if (_cache.TryGetValue(cacheKey, out IReadOnlyList<PlaceResult>? cached) && cached is not null)
            return new(cached, null, SearchesLeftToday());

        lock (_gate)
        {
            ResetIfNewDay();
            if (_used >= MaxSearchesPerDay)
                return new([], $"Limite de {MaxSearchesPerDay} buscas por dia atingido. Tente amanhã.", 0);
            _used++;
        }

        var (elements, error) = await RunAsync(query, ct);
        if (elements is null) return new([], error, SearchesLeftToday());

        var fallbackCity = CleanText(request.City);
        var places = elements
            .Select(e => Map(e, fallbackCity, request.State))
            .Where(p => p is not null)
            .Cast<PlaceResult>()
            .GroupBy(p => (Normalize(p.Name), Normalize(p.City ?? "")))
            .Select(g => g.OrderByDescending(p => (p.Phone is null ? 0 : 2) + (p.Instagram is null ? 0 : 1)).First())
            .ToList();
        _cache.Set(cacheKey, (IReadOnlyList<PlaceResult>)places, SearchTtl);
        // A importação usa estes dados sem consultar de novo.
        foreach (var place in places) _cache.Set("osm:place:" + place.PlaceId, place, PlaceTtl);
        return new(places, null, SearchesLeftToday());
    }

    public async Task<PlaceResult?> GetAsync(string placeId, CancellationToken ct)
    {
        if (!IsValidPlaceId(placeId)) return null;
        if (_cache.TryGetValue("osm:place:" + placeId, out PlaceResult? cached) && cached is not null) return cached;
        var (type, id) = SplitId(placeId);
        var (elements, _) = await RunAsync($"[out:json][timeout:25];{type}({id});out center meta;", ct);
        var place = elements?.Select(e => Map(e, null, null)).FirstOrDefault(p => p is not null);
        if (place is not null) _cache.Set("osm:place:" + placeId, place, PlaceTtl);
        return place;
    }

    public async Task<IReadOnlyDictionary<string, PlacePoint>> GetCoordinatesAsync(IReadOnlyList<string> placeIds, CancellationToken ct)
    {
        var result = new Dictionary<string, PlacePoint>(StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (var id in placeIds.Where(IsValidPlaceId).Distinct(StringComparer.Ordinal))
        {
            if (_cache.TryGetValue("osm:place:" + id, out PlaceResult? cached) && cached?.Latitude is { } lat && cached.Longitude is { } lon)
                result[id] = new PlacePoint(lat, lon, cached.EditedAt, cached.SegmentHint);
            else
                missing.Add(id);
        }
        if (missing.Count == 0) return result;
        var (elements, _) = await RunAsync(BuildCoordinatesQuery(missing), ct);
        foreach (var e in elements ?? [])
        {
            if (!e.TryGetProperty("type", out var t) || !e.TryGetProperty("id", out var i)) continue;
            if (Coordinates(e) is { } point) result[$"osm:{t.GetString()}/{i.GetInt64()}"] = new PlacePoint(point.Lat, point.Lon, EditedAt(e), HintFromTags(e));
        }
        return result;
    }

    /// <summary>Consulta Overpass só com a posição (sem etiquetas) de vários lugares.</summary>
    public static string BuildCoordinatesQuery(IEnumerable<string> placeIds)
    {
        var sb = new StringBuilder("[out:json][timeout:25];(");
        foreach (var group in placeIds.Where(IsValidPlaceId).Select(SplitId).GroupBy(x => x.Type))
            sb.Append(group.Key).Append("(id:").Append(string.Join(',', group.Select(x => x.Id))).Append(");");
        sb.Append(");out center meta;");
        return sb.ToString();
    }

    /// <summary>Segmento provável pelas etiquetas do elemento ("out meta" traz as etiquetas); null sem nome ou sem palpite.</summary>
    internal static string? HintFromTags(JsonElement e)
    {
        if (!e.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Object) return null;
        string? Tag(string key) => tags.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;
        return Tag("name") is { } name ? GuessSegment(name, Tag("cuisine"), Tag("amenity"), Tag("shop")) : null;
    }

    /// <summary>Última edição do lugar no OpenStreetMap ("timestamp", com "out meta"); null quando não veio.</summary>
    internal static DateTime? EditedAt(JsonElement e) =>
        e.TryGetProperty("timestamp", out var ts) && ts.ValueKind == JsonValueKind.String
        && DateTime.TryParse(ts.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
            ? DateTime.SpecifyKind(at, DateTimeKind.Utc)
            : null;

    /// <summary>Posição do elemento: lat/lon do ponto ou o centro (way/relation com "out center").</summary>
    internal static (double Lat, double Lon)? Coordinates(JsonElement e)
    {
        static (double Lat, double Lon)? Read(JsonElement el) =>
            el.TryGetProperty("lat", out var la) && el.TryGetProperty("lon", out var lo) && la.ValueKind == JsonValueKind.Number && lo.ValueKind == JsonValueKind.Number
                ? (la.GetDouble(), lo.GetDouble())
                : null;
        if (Read(e) is { } p) return p;
        return e.TryGetProperty("center", out var c) && c.ValueKind == JsonValueKind.Object ? Read(c) : null;
    }

    // ---------------------------------------------------------------------------------------

    /// <summary>"osm:node/123", "osm:way/45" ou "osm:relation/6".</summary>
    public static bool IsValidPlaceId(string? id) => id is not null && PlaceIdRegex().IsMatch(id);

    private static (string Type, string Id) SplitId(string placeId)
    {
        var rest = placeId[4..];
        var slash = rest.IndexOf('/');
        return (rest[..slash], rest[(slash + 1)..]);
    }

    /// <summary>"Ribeirão Preto SP", "Ribeirão Preto - SP" ou "Ribeirão Preto/SP" → cidade + UF.</summary>
    public static (string City, string? State) ParseCity(string? city, string? state)
    {
        var text = CleanText(city);
        var uf = state?.Trim().ToUpperInvariant();
        var m = CityUfRegex().Match(text);
        if (m.Success && Ufs.Contains(m.Groups[2].Value.ToUpperInvariant()))
        {
            text = m.Groups[1].Value.Trim();
            uf ??= m.Groups[2].Value.ToUpperInvariant();
        }
        return (text, uf is not null && Ufs.Contains(uf) ? uf : null);
    }

    /// <summary>Consulta Overpass para a busca; null quando falta a cidade.</summary>
    public static string? BuildSearchQuery(PlaceSearchRequest request)
    {
        var (city, uf) = ParseCity(request.City, request.State);
        if (city.Length < 2) return null;
        var cityRegex = AccentInsensitive(city);
        var term = CleanText(request.Term);

        var sb = new StringBuilder("[out:json][timeout:60];");
        if (uf is not null)
            sb.Append(CultureInfo.InvariantCulture, $"area[\"ISO3166-2\"=\"BR-{uf}\"]->.uf;rel(area.uf)");
        else
            sb.Append("rel");
        sb.Append(CultureInfo.InvariantCulture, $"[\"boundary\"=\"administrative\"][\"admin_level\"=\"8\"][\"name\"~\"^{cityRegex}$\",i];map_to_area->.a;(");
        foreach (var filter in Filters(request.Segment, term.Length >= 2 ? AccentInsensitive(term) : null))
            sb.Append("nwr(area.a)").Append(filter).Append(';');
        sb.Append(CultureInfo.InvariantCulture, $");out center meta {MaxResults};");
        return sb.ToString();
    }

    private const string Food = "[\"amenity\"~\"^(restaurant|fast_food|ice_cream|cafe)$\"]";
    private const string Shops = "[\"shop\"~\"^(bakery|confectionery|pastry|butcher)$\"]";
    private const string Meals = "[\"amenity\"~\"^(restaurant|fast_food)$\"]";

    private static IEnumerable<string> Filters(string? segment, string? termRegex)
    {
        if (termRegex is not null)
        {
            yield return $"{Food}[\"name\"~\"{termRegex}\",i]";
            yield return $"{Shops}[\"name\"~\"{termRegex}\",i]";
            yield break;
        }
        switch (segment)
        {
            case "pizzaria":
                yield return $"{Meals}[\"cuisine\"~\"pizza\",i]";
                yield return $"{Meals}[\"name\"~\"pizz\",i]";
                break;
            case "hamburgueria":
                yield return $"{Meals}[\"cuisine\"~\"burger\",i]";
                yield return $"{Meals}[\"name\"~\"burg|hamb\",i]";
                break;
            case "lanchonete":
                yield return "[\"amenity\"=\"fast_food\"]";
                yield return $"{Food}[\"name\"~\"lanch|dog|sandu|beirute\",i]";
                break;
            case "acai":
                yield return "[\"amenity\"=\"ice_cream\"]";
                yield return $"{Food}[\"cuisine\"~\"acai|açaí|ice_cream\",i]";
                yield return $"{Food}[\"name\"~\"a[cç]a[ií]|sorvet\",i]";
                break;
            case "marmitaria":
                yield return "[\"amenity\"=\"restaurant\"][\"cuisine\"~\"regional|brazilian|buffet\",i]";
                yield return $"{Meals}[\"name\"~\"marmit|self|quilo|caseir|comida|cozinha|restaurante\",i]";
                break;
            case "confeitaria":
                yield return "[\"shop\"~\"^(confectionery|pastry)$\"]";
                yield return $"{Food}[\"name\"~\"doce|bolo|confeit|brigadeir\",i]";
                break;
            case "salgaderia":
                yield return $"{Food}[\"name\"~\"salgad|coxinha|empad\",i]";
                yield return $"{Food}[\"cuisine\"~\"savory\",i]";
                break;
            case "japones":
                yield return $"{Meals}[\"cuisine\"~\"sushi|japanese\",i]";
                yield return $"{Meals}[\"name\"~\"sush|japa|temak|nikkei\",i]";
                break;
            case "pastelaria":
                yield return $"{Food}[\"name\"~\"pastel\",i]";
                yield return $"{Food}[\"cuisine\"~\"pastel\",i]";
                break;
            case "esfiharia":
                yield return $"{Meals}[\"cuisine\"~\"arab|lebanese|middle_eastern\",i]";
                yield return $"{Meals}[\"name\"~\"esfi[hr]|arab|kibe|quibe\",i]";
                break;
            case "adega":
                yield return "[\"shop\"~\"^(alcohol|beverages|wine)$\"]";
                yield return "[\"shop\"][\"name\"~\"adega|bebida|conveni\",i]";
                break;
            case "padaria":
                yield return "[\"shop\"=\"bakery\"]";
                yield return "[\"shop\"][\"name\"~\"padaria|panific\",i]";
                break;
            case "acougue":
                yield return "[\"shop\"=\"butcher\"]";
                break;
            case "gas":
                yield return "[\"shop\"~\"^(gas|water)$\"]";
                break;
            default:
                yield return Food;
                yield return Shops;
                break;
        }
    }

    private async Task<(List<JsonElement>? Elements, string? Error)> RunAsync(string query, CancellationToken ct)
    {
        var client = _http.CreateClient(HttpClientName);
        // Duas rodadas: os servidores gratuitos recusam (429) consultas seguidas do mesmo endereço.
        for (var round = 0; round < 2; round++)
        {
        if (round > 0) await Task.Delay(RetryDelay, ct);
        foreach (var endpoint in _endpoints)
        {
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attempt.CancelAfter(AttemptTimeout);
            var token = attempt.Token;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("data", query)]),
                };
                req.Headers.UserAgent.ParseAdd("WaDelivery-Prospeccao/1.0");
                using var res = await client.SendAsync(req, token);
                if (res.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.GatewayTimeout or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable)
                    continue; // servidor lotado: tenta o próximo
                if (!res.IsSuccessStatusCode) continue;
                var media = res.Content.Headers.ContentType?.MediaType ?? "";
                if (!media.Contains("json", StringComparison.OrdinalIgnoreCase)) continue; // página de erro em HTML/XML
                using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(token), cancellationToken: token);
                if (!doc.RootElement.TryGetProperty("elements", out var elements)) continue;
                return (elements.EnumerateArray().Select(e => e.Clone()).ToList(), null);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
            {
                // tenta o próximo servidor
            }
        }
        }
        return (null, "Os servidores gratuitos do OpenStreetMap estão ocupados agora. Tente de novo em alguns minutos.");
    }

    internal static PlaceResult? Map(JsonElement e, string? fallbackCity, string? fallbackState)
    {
        if (!e.TryGetProperty("tags", out var tags) || !e.TryGetProperty("type", out var typeEl) || !e.TryGetProperty("id", out var idEl))
            return null;
        string? Tag(string key) => tags.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;

        var name = Tag("name");
        if (name is null) return null;
        // Redes e franquias (brand) não são o público: têm sistema próprio.
        if (Tag("brand") is not null || Tag("brand:wikidata") is not null) return null;
        if (Tag("disused:amenity") is not null || Tag("disused:shop") is not null) return null;

        var type = typeEl.GetString();
        var id = idEl.GetInt64();
        var phone = FirstPhone(Tag("contact:whatsapp") ?? Tag("mobile") ?? Tag("contact:mobile") ?? Tag("phone") ?? Tag("contact:phone"));
        var website = Tag("website") ?? Tag("contact:website");
        if (website is not null && !website.StartsWith("http", StringComparison.OrdinalIgnoreCase)) website = "https://" + website;
        var address = string.Join(", ", new[] { Tag("addr:street"), Tag("addr:housenumber"), Tag("addr:suburb") }.Where(x => x is not null));
        var state = Tag("addr:state") is { Length: 2 } st ? st.ToUpperInvariant() : fallbackState;

        return new PlaceResult(
            $"osm:{type}/{id}",
            Trim(name, 150)!,
            Trim(address, 250),
            Trim(Tag("addr:city") is { } c && !c.Contains('-') ? c : fallbackCity, 80),
            state,
            Trim(phone, 30),
            Trim(website, 300),
            $"https://www.openstreetmap.org/{type}/{id}",
            ProspectRules.NormalizeInstagram(Tag("contact:instagram") ?? Tag("instagram")),
            GuessSegment(name, Tag("cuisine"), Tag("amenity"), Tag("shop")),
            Trim(Tag("opening_hours"), 200),
            Coordinates(e)?.Lat,
            Coordinates(e)?.Lon,
            EditedAt(e));
    }

    /// <summary>Segmento provável pelo nome e pelas etiquetas do OSM (null quando não dá para saber).</summary>
    public static string? GuessSegment(string name, string? cuisine, string? amenity, string? shop)
    {
        var n = Normalize(name);
        var c = Normalize(cuisine ?? "");
        if (c.Contains("pizza") || n.Contains("pizz")) return "pizzaria";
        if (c.Contains("burger") || n.Contains("burg") || n.Contains("hamb")) return "hamburgueria";
        if (c.Contains("acai") || n.Contains("acai") || n.Contains("assai")) return "acai";
        if (c.Contains("sushi") || c.Contains("japanese") || n.Contains("sush") || n.Contains("temak") || n.Contains("japa") || n.Contains("nikkei")) return "japones";
        if (shop is "alcohol" or "beverages" or "wine" || n.Contains("adega")) return "adega";
        if (shop == "butcher" || n.Contains("acougue")) return "acougue";
        if (shop is "gas" or "water") return "gas";
        // "Padaria e Confeitaria X" é padaria; confeitaria só pela etiqueta ou pelo nome sem "padaria".
        if (n.Contains("padaria") || n.Contains("panific")) return "padaria";
        if (shop is "confectionery" or "pastry" || n.Contains("confeit") || n.Contains("bolo") || (n.Contains("doce") && !n.Contains("bar") && !n.Contains("cachac"))) return "confeitaria";
        if (n.Contains("esfi") || c.Contains("arab") || c.Contains("lebanese") || c.Contains("middle_eastern")) return "esfiharia";
        if (n.Contains("pastel") || c.Contains("pastel")) return "pastelaria";
        if (n.Contains("salgad") || n.Contains("coxinha")) return "salgaderia";
        if (shop == "bakery") return "padaria";
        if (n.Contains("marmit") || n.Contains("self") || n.Contains("quilo") || c.Contains("regional") || c.Contains("brazilian") || c.Contains("buffet")) return "marmitaria";
        if (amenity == "ice_cream" || n.Contains("sorvet")) return "acai";
        if (amenity == "fast_food" || n.Contains("lanch")) return "lanchonete";
        return null;
    }

    private static string? FirstPhone(string? value) => value?.Split(';', ',')[0].Trim();

    private static string? Trim(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().Length <= max ? value.Trim() : value.Trim()[..max];

    /// <summary>Só letras, números, espaço, hífen e apóstrofo (nada que quebre a consulta).</summary>
    private static string CleanText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var sb = new StringBuilder();
        foreach (var ch in value.Trim())
            if (char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '\'' or '/') sb.Append(ch);
        var text = MultiSpace().Replace(sb.ToString(), " ").Trim();
        return text.Length > 60 ? text[..60] : text;
    }

    /// <summary>"Ribeirao Preto" → regex que casa com "Ribeirão Preto" (vogais e ç com ou sem acento).</summary>
    public static string AccentInsensitive(string text)
    {
        var sb = new StringBuilder();
        foreach (var ch in Normalize(text))
        {
            sb.Append(ch switch
            {
                'a' => "[aáàâãäAÁÀÂÃÄ]",
                'e' => "[eéèêëEÉÈÊË]",
                'i' => "[iíìîïIÍÌÎÏ]",
                'o' => "[oóòôõöOÓÒÔÕÖ]",
                'u' => "[uúùûüUÚÙÛÜ]",
                'c' => "[cçCÇ]",
                ' ' or '-' or '/' => "[ -]",
                '\'' => ".",
                _ when char.IsAsciiLetterOrDigit(ch) => ch.ToString(),
                _ => ".",
            });
        }
        return sb.ToString();
    }

    private static string Normalize(string text)
    {
        var normalized = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString();
    }

    private void ResetIfNewDay()
    {
        var today = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime.AddHours(-3)); // dia de São Paulo
        if (today != _day)
        {
            _day = today;
            _used = 0;
        }
    }

    [GeneratedRegex(@"^osm:(node|way|relation)/\d{1,15}$")]
    private static partial Regex PlaceIdRegex();

    [GeneratedRegex(@"^(.*?)[\s,/-]+([A-Za-z]{2})$")]
    private static partial Regex CityUfRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpace();
}
