using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using Serilog;

namespace Catalog.Api.Services;

/// <summary>Foto de banco de imagens já normalizada para o painel.</summary>
public sealed record StockPhoto(
    string Source,
    string Id,
    string ThumbUrl,
    int Width,
    int Height,
    string Author,
    string AuthorUrl,
    string PageUrl);

/// <param name="BroadenedTo">Termo mais amplo usado quando o original trouxe poucas fotos (ex.: "pizza calabresa" → "pizza").</param>
public sealed record StockPhotoSearchResult(IReadOnlyList<StockPhoto> Photos, bool HasMore, string? BroadenedTo = null);

public sealed record StockPhotoDownload(byte[] Bytes, string ContentType);

/// <summary>
/// Busca de fotos em bancos de imagem com licença livre para uso comercial (Pexels, Unsplash e Pixabay).
/// As chaves ficam só no servidor (<c>ImageSearch:PexelsApiKey</c>, <c>ImageSearch:UnsplashAccessKey</c>,
/// <c>ImageSearch:PixabayApiKey</c> — a do Pixabay vai na URL, por isso o cliente HTTP dele não registra log);
/// sem chave a fonte fica desligada. O download nunca usa URL vinda do cliente: os metadados são
/// buscados de novo pelo id e só hosts conhecidos são aceitos (sem SSRF).
/// </summary>
public sealed partial class StockPhotoService
{
    public const string PexelsClient = "pexels";
    public const string UnsplashClient = "unsplash";
    public const string PixabayClient = "pixabay";
    public const int PageSize = 12;
    public const long MaxDownloadBytes = 5 * 1024 * 1024;

    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(1);
    private static readonly TimeSpan PixabayRetryDelay = TimeSpan.FromMilliseconds(1200);
    private const string UnsplashUtm = "utm_source=wadelivery&utm_medium=referral";

    private readonly IHttpClientFactory _http;
    private readonly IMemoryCache _cache;
    private readonly string? _pexelsKey;
    private readonly string? _unsplashKey;
    private readonly string? _pixabayKey;

    public StockPhotoService(IHttpClientFactory http, IConfiguration config, IMemoryCache cache)
    {
        _http = http;
        _cache = cache;
        _pexelsKey = NullIfBlank(config["ImageSearch:PexelsApiKey"]);
        _unsplashKey = NullIfBlank(config["ImageSearch:UnsplashAccessKey"]);
        _pixabayKey = NullIfBlank(config["ImageSearch:PixabayApiKey"]);
    }

    public bool PexelsEnabled => _pexelsKey is not null;
    public bool UnsplashEnabled => _unsplashKey is not null;
    public bool PixabayEnabled => _pixabayKey is not null;
    public bool Enabled => PexelsEnabled || UnsplashEnabled || PixabayEnabled;

    public static bool IsValidQuery(string? q) => q is not null && q.Trim().Length is >= 2 and <= 80;

    public static bool IsValidId(string? source, string? id) => source switch
    {
        "pexels" => id is not null && PexelsId().IsMatch(id),
        "unsplash" => id is not null && UnsplashId().IsMatch(id),
        "pixabay" => id is not null && PexelsId().IsMatch(id), // também numérico
        _ => false
    };

    /// <summary>Abaixo disso a busca é ampliada (nomes de cardápio muito específicos quase não têm fotos).</summary>
    public const int MinResultsBeforeBroadening = 6;

    public async Task<StockPhotoSearchResult> SearchAsync(string query, int page, CancellationToken ct)
    {
        query = NormalizeQuery(query);
        page = Math.Clamp(page, 1, 50);
        var cacheKey = $"stock-photos:{query.ToLowerInvariant()}:{page}:{PexelsEnabled}:{UnsplashEnabled}:{PixabayEnabled}";
        if (_cache.TryGetValue(cacheKey, out StockPhotoSearchResult? cached) && cached is not null)
            return cached;

        var broadenKey = $"stock-photos-broadened:{query.ToLowerInvariant()}:{PexelsEnabled}:{UnsplashEnabled}:{PixabayEnabled}";
        StockPhotoSearchResult result;
        if (page > 1 && _cache.TryGetValue(broadenKey, out string? broadened) && broadened is not null)
        {
            // Próximas páginas seguem o termo ampliado da primeira página.
            var more = await SearchSourcesAsync(broadened, page, ct);
            result = more with { BroadenedTo = broadened };
        }
        else
        {
            result = await SearchSourcesAsync(query, page, ct);
            if (page == 1 && result.Photos.Count < MinResultsBeforeBroadening)
            {
                // "Pizza Calabresa" quase não tem fotos: tenta "Pizza", mantendo as específicas primeiro.
                var shorter = query;
                while ((shorter = DropLastWord(shorter)) is not null)
                {
                    var wider = await SearchSourcesAsync(shorter, 1, ct);
                    if (wider.Photos.Count == 0) continue;
                    var seen = result.Photos.Select(p => p.Source + ":" + p.Id).ToHashSet();
                    var merged = result.Photos.Concat(wider.Photos.Where(p => seen.Add(p.Source + ":" + p.Id))).ToList();
                    result = new StockPhotoSearchResult(merged, wider.HasMore, shorter);
                    _cache.Set(broadenKey, shorter, CacheTtl);
                    break;
                }
            }
        }

        if (result.Photos.Count > 0) _cache.Set(cacheKey, result, CacheTtl);
        return result;
    }

    private static string NormalizeQuery(string query) => Regex.Replace(query.Trim(), @"\s+", " ");

    /// <summary>"suco de laranja natural" → "suco de laranja" → "suco"; null quando sobra uma palavra.</summary>
    public static string? DropLastWord(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count <= 1) return null;
        words.RemoveAt(words.Count - 1);
        // Não termina em preposição/artigo ("suco de" → "suco").
        while (words.Count > 1 && words[^1].ToLowerInvariant() is "de" or "da" or "do" or "das" or "dos" or "com" or "e" or "a" or "o" or "na" or "no" or "ao" or "à")
            words.RemoveAt(words.Count - 1);
        var shorter = string.Join(' ', words);
        return shorter.Length >= 2 ? shorter : null;
    }

    private async Task<StockPhotoSearchResult> SearchSourcesAsync(string query, int page, CancellationToken ct)
    {
        var pexels = PexelsEnabled ? SafeSearch("pexels", () => SearchPexelsAsync(query, page, ct)) : Task.FromResult<(List<StockPhoto>, bool)>(([], false));
        var unsplash = UnsplashEnabled ? SafeSearch("unsplash", () => SearchUnsplashAsync(query, page, ct)) : Task.FromResult<(List<StockPhoto>, bool)>(([], false));
        var pixabay = PixabayEnabled ? SafeSearch("pixabay", () => SearchPixabayAsync(query, page, ct)) : Task.FromResult<(List<StockPhoto>, bool)>(([], false));
        await Task.WhenAll(pexels, unsplash, pixabay);

        var (p, pMore) = pexels.Result;
        var (u, uMore) = unsplash.Result;
        var (x, xMore) = pixabay.Result;
        // Intercala as fontes para a grade não ficar "toda Pexels, depois toda Unsplash".
        var merged = new List<StockPhoto>(p.Count + u.Count + x.Count);
        for (var i = 0; i < Math.Max(p.Count, Math.Max(u.Count, x.Count)); i++)
        {
            if (i < p.Count) merged.Add(p[i]);
            if (i < u.Count) merged.Add(u[i]);
            if (i < x.Count) merged.Add(x[i]);
        }

        return new StockPhotoSearchResult(merged, pMore || uMore || xMore);
    }

    /// <summary>Baixa a foto escolhida (tamanho médio). Retorna null se a fonte/id não existir.</summary>
    public async Task<StockPhotoDownload?> DownloadAsync(string source, string id, CancellationToken ct)
    {
        if (!IsValidId(source, id)) return null;
        string? imageUrl;
        string? downloadLocation = null;

        if (source == "pexels")
        {
            if (!PexelsEnabled) return null;
            using var doc = await GetJsonAsync(PexelsClient, $"https://api.pexels.com/v1/photos/{id}", PexelsAuth, ct);
            if (doc is null) return null;
            imageUrl = Str(doc.RootElement, "src", "large");
        }
        else if (source == "pixabay")
        {
            if (!PixabayEnabled) return null;
            using var doc = await GetJsonAsync(PixabayClient, PixabayUrl($"id={id}"), static _ => { }, ct);
            if (doc is null || !doc.RootElement.TryGetProperty("hits", out var hits) || hits.ValueKind != JsonValueKind.Array || hits.GetArrayLength() == 0)
                return null;
            imageUrl = Str(hits[0], "largeImageURL") ?? Str(hits[0], "webformatURL");
        }
        else
        {
            if (!UnsplashEnabled) return null;
            using var doc = await GetJsonAsync(UnsplashClient, $"https://api.unsplash.com/photos/{id}", UnsplashAuth, ct);
            if (doc is null) return null;
            imageUrl = Str(doc.RootElement, "urls", "regular");
            downloadLocation = Str(doc.RootElement, "links", "download_location");
        }

        if (!IsAllowedImageUrl(source, imageUrl)) return null;

        var client = _http.CreateClient(source switch { "pexels" => PexelsClient, "pixabay" => PixabayClient, _ => UnsplashClient });
        using var response = await client.GetAsync(imageUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) return null;
        if (response.Content.Headers.ContentLength is > MaxDownloadBytes) return null;
        var contentType = response.Content.Headers.ContentType?.MediaType ?? "image/jpeg";
        if (!contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return null;

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxDownloadBytes) return null;
            buffer.Write(chunk, 0, read);
        }

        // Exigência da API do Unsplash: registrar o uso da foto (falha aqui não impede o uso).
        if (downloadLocation is not null && IsAllowedApiUrl(downloadLocation, "api.unsplash.com"))
        {
            try
            {
                using var _ = await GetJsonAsync(UnsplashClient, downloadLocation, UnsplashAuth, ct);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Unsplash download_location falhou");
            }
        }

        return new StockPhotoDownload(buffer.ToArray(), contentType);
    }

    public static bool IsAllowedImageUrl(string source, string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        if (!uri.IsDefaultPort) return false;
        // Pixabay: as imagens vêm de pixabay.com/get/… (links temporários) ou do cdn.pixabay.com.
        if (source == "pixabay")
            return uri.Host.Equals("pixabay.com", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Equals("cdn.pixabay.com", StringComparison.OrdinalIgnoreCase);
        var host = source == "pexels" ? "images.pexels.com" : "images.unsplash.com";
        return string.Equals(uri.Host, host, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAllowedApiUrl(string url, string host) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && string.Equals(uri.Host, host, StringComparison.OrdinalIgnoreCase);

    private async Task<(List<StockPhoto>, bool)> SearchPexelsAsync(string query, int page, CancellationToken ct)
    {
        var url = $"https://api.pexels.com/v1/search?query={Uri.EscapeDataString(query)}&page={page}&per_page={PageSize}&locale=pt-BR";
        using var doc = await GetJsonAsync(PexelsClient, url, PexelsAuth, ct);
        var list = new List<StockPhoto>();
        if (doc is null || !doc.RootElement.TryGetProperty("photos", out var photos) || photos.ValueKind != JsonValueKind.Array)
            return (list, false);
        foreach (var ph in photos.EnumerateArray())
        {
            var id = ph.TryGetProperty("id", out var idEl) ? idEl.ToString() : null;
            var thumb = Str(ph, "src", "medium");
            if (!IsValidId("pexels", id) || !IsAllowedImageUrl("pexels", thumb)) continue;
            list.Add(new StockPhoto("pexels", id!, thumb!, Int(ph, "width"), Int(ph, "height"),
                Str(ph, "photographer") ?? "Pexels", Str(ph, "photographer_url") ?? "https://www.pexels.com",
                Str(ph, "url") ?? "https://www.pexels.com"));
        }
        var hasMore = doc.RootElement.TryGetProperty("next_page", out var next) && next.ValueKind == JsonValueKind.String;
        return (list, hasMore);
    }

    private async Task<(List<StockPhoto>, bool)> SearchUnsplashAsync(string query, int page, CancellationToken ct)
    {
        var url = $"https://api.unsplash.com/search/photos?query={Uri.EscapeDataString(query)}&page={page}&per_page={PageSize}&lang=pt";
        using var doc = await GetJsonAsync(UnsplashClient, url, UnsplashAuth, ct);
        var list = new List<StockPhoto>();
        if (doc is null || !doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return (list, false);
        foreach (var ph in results.EnumerateArray())
        {
            var id = Str(ph, "id");
            var thumb = Str(ph, "urls", "small");
            if (!IsValidId("unsplash", id) || !IsAllowedImageUrl("unsplash", thumb)) continue;
            list.Add(new StockPhoto("unsplash", id!, thumb!, Int(ph, "width"), Int(ph, "height"),
                Str(ph, "user", "name") ?? "Unsplash",
                WithUtm(Str(ph, "user", "links", "html") ?? "https://unsplash.com"),
                WithUtm(Str(ph, "links", "html") ?? "https://unsplash.com")));
        }
        var totalPages = doc.RootElement.TryGetProperty("total_pages", out var tp) && tp.TryGetInt32(out var t) ? t : 0;
        return (list, page < totalPages);
    }

    /// <summary>API do Pixabay: a chave vai na query string (o cliente HTTP "pixabay" não registra log).</summary>
    private string PixabayUrl(string extra) =>
        $"https://pixabay.com/api/?key={Uri.EscapeDataString(_pixabayKey ?? "")}&{extra}";

    private async Task<(List<StockPhoto>, bool)> SearchPixabayAsync(string query, int page, CancellationToken ct)
    {
        var url = PixabayUrl($"q={Uri.EscapeDataString(query)}&lang=pt&image_type=photo&safesearch=true&page={page}&per_page={PageSize}");
        using var doc = await GetJsonAsync(PixabayClient, url, static _ => { }, ct);
        var list = new List<StockPhoto>();
        if (doc is null || !doc.RootElement.TryGetProperty("hits", out var hits) || hits.ValueKind != JsonValueKind.Array)
            return (list, false);
        foreach (var ph in hits.EnumerateArray())
        {
            var id = ph.TryGetProperty("id", out var idEl) ? idEl.ToString() : null;
            var thumb = Str(ph, "webformatURL");
            if (!IsValidId("pixabay", id) || !IsAllowedImageUrl("pixabay", thumb)) continue;
            var user = Str(ph, "user") ?? "Pixabay";
            var userId = ph.TryGetProperty("user_id", out var uid) ? uid.ToString() : "";
            list.Add(new StockPhoto("pixabay", id!, thumb!, Int(ph, "imageWidth"), Int(ph, "imageHeight"), user,
                userId.Length > 0 ? $"https://pixabay.com/users/{Uri.EscapeDataString(user)}-{userId}/" : "https://pixabay.com",
                Str(ph, "pageURL") ?? "https://pixabay.com"));
        }
        // A API entrega no máximo 500 resultados por busca (totalHits).
        var total = doc.RootElement.TryGetProperty("totalHits", out var th) && th.TryGetInt32(out var n) ? n : 0;
        return (list, page * PageSize < Math.Min(total, 500));
    }

    private static async Task<(List<StockPhoto>, bool)> SafeSearch(string source, Func<Task<(List<StockPhoto>, bool)>> search)
    {
        try
        {
            return await search();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning(ex, "Busca de fotos falhou na fonte {Source}", source);
            return ([], false);
        }
    }

    private void PexelsAuth(HttpRequestMessage req) => req.Headers.TryAddWithoutValidation("Authorization", _pexelsKey);

    private void UnsplashAuth(HttpRequestMessage req)
    {
        req.Headers.Authorization = new AuthenticationHeaderValue("Client-ID", _unsplashKey);
        req.Headers.TryAddWithoutValidation("Accept-Version", "v1");
    }

    private async Task<JsonDocument?> GetJsonAsync(string clientName, string url, Action<HttpRequestMessage> auth, CancellationToken ct)
    {
        var client = _http.CreateClient(clientName);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        auth(req);
        var res = await client.SendAsync(req, ct);
        // Pixabay: um 429 eventual (rajada) é repetido uma vez. O User-Agent do cliente (Program.cs) evita o limite de
        // uma consulta a cada ~10 s que o Pixabay aplica a requisições sem User-Agent.
        if (res.StatusCode == System.Net.HttpStatusCode.TooManyRequests && clientName == PixabayClient)
        {
            res.Dispose();
            await Task.Delay(PixabayRetryDelay, ct);
            using var retry = new HttpRequestMessage(HttpMethod.Get, url);
            auth(retry);
            res = await client.SendAsync(retry, ct);
        }
        using var _ = res;
        if (!res.IsSuccessStatusCode)
        {
            // Cabeçalhos de limite e o começo da resposta ajudam a entender recusas (a resposta não traz a chave).
            var remaining = res.Headers.TryGetValues("X-RateLimit-Remaining", out var rl) ? string.Join(",", rl) : null;
            var retryAfter = res.Headers.RetryAfter?.ToString();
            var body = await res.Content.ReadAsStringAsync(ct);
            Log.Warning("Fonte de fotos {Client} respondeu {Status} (restantes {Remaining}, retry-after {RetryAfter}): {Body}",
                clientName, (int)res.StatusCode, remaining, retryAfter, body.Length > 160 ? body[..160] : body);
            return null;
        }
        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    private static string WithUtm(string url) => url + (url.Contains('?') ? "&" : "?") + UnsplashUtm;

    private static string? Str(JsonElement el, params string[] path)
    {
        foreach (var key in path)
        {
            if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(key, out el)) return null;
        }
        return el.ValueKind == JsonValueKind.String ? el.GetString() : null;
    }

    private static int Int(JsonElement el, string key) =>
        el.TryGetProperty(key, out var v) && v.TryGetInt32(out var n) ? n : 0;

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex("^[0-9]{1,15}$")]
    private static partial Regex PexelsId();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,40}$")]
    private static partial Regex UnsplashId();
}
