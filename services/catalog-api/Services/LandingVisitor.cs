using System.Text;

namespace Catalog.Api.Services;

/// <summary>
/// Dados do visitante enviados uma vez por visita (primeiro evento <c>visit</c> da sessão e <c>signup_done</c>).
/// Nada aqui pede permissão: estado/cidade/país vêm da localização aproximada do IP feita pela hospedagem
/// (cabeçalhos da Vercel, lidos em <c>app/api/visitor-geo</c>), origem pelo referrer/UTM e "voltou" por uma
/// marca sem identificador no navegador. Dispositivo, sistema e navegador saem do User-Agent no servidor.
/// </summary>
public sealed record LandingVisitorRequest(
    string? Uf = null,
    string? City = null,
    string? Country = null,
    string? UtmSource = null,
    string? Referrer = null,
    bool? Returning = null,
    bool? Touch = null);

/// <summary>Visitante já normalizado: cada campo é uma chave curta e previsível (ou null).</summary>
public sealed record LandingVisitorDims(
    string Device,
    string Os,
    string Browser,
    string Source,
    string? Uf,
    string? City,
    string? Country,
    bool? Returning);

/// <summary>Regras puras de normalização do visitante da landing (sem banco).</summary>
public static class LandingVisitor
{
    public static readonly IReadOnlySet<string> Ufs = new HashSet<string>(StringComparer.Ordinal)
    {
        "AC", "AL", "AP", "AM", "BA", "CE", "DF", "ES", "GO", "MA", "MT", "MS", "MG", "PA",
        "PB", "PR", "PE", "PI", "RJ", "RN", "RS", "RO", "RR", "SC", "SP", "SE", "TO"
    };

    public const int MaxCityLength = 40;

    /// <summary>
    /// Robôs conhecidos (buscadores, prévias de link, testes automáticos) não contam no funil. Sem User-Agent
    /// não é tratado como robô: o contador continua contando como antes desta regra.
    /// </summary>
    public static bool IsBot(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return false;
        var ua = userAgent.ToLowerInvariant();
        string[] marks = ["bot", "crawl", "spider", "slurp", "headless", "lighthouse", "pagespeed",
            "facebookexternalhit", "preview", "python-requests", "curl/", "wget/", "httpclient", "postman"];
        return marks.Any(m => ua.Contains(m, StringComparison.Ordinal));
    }

    /// <summary>celular | tablet | computador. iPad recente se diz "Macintosh": a tela de toque desempata.</summary>
    public static string Device(string? userAgent, bool? touch = null)
    {
        var ua = userAgent ?? "";
        if (Has(ua, "iPad") || Has(ua, "Tablet") || (Has(ua, "Android") && !Has(ua, "Mobile"))) return "tablet";
        if (Has(ua, "Macintosh") && touch == true) return "tablet";
        if (Has(ua, "Mobi") || Has(ua, "iPhone") || Has(ua, "iPod") || Has(ua, "Android")) return "celular";
        return "computador";
    }

    /// <summary>android | ios | windows | macos | chromeos | linux | outro.</summary>
    public static string Os(string? userAgent, bool? touch = null)
    {
        var ua = userAgent ?? "";
        if (Has(ua, "Android")) return "android";
        if (Has(ua, "iPhone") || Has(ua, "iPad") || Has(ua, "iPod")) return "ios";
        if (Has(ua, "Macintosh")) return touch == true ? "ios" : "macos";
        if (Has(ua, "Windows")) return "windows";
        if (Has(ua, "CrOS")) return "chromeos";
        if (Has(ua, "Linux")) return "linux";
        return "outro";
    }

    /// <summary>
    /// instagram | facebook | samsung | edge | opera | firefox | chrome | safari | outro. Os navegadores
    /// internos do Instagram e do Facebook vêm primeiro: dizem de onde a pessoa abriu o link.
    /// </summary>
    public static string Browser(string? userAgent)
    {
        var ua = userAgent ?? "";
        if (Has(ua, "Instagram")) return "instagram";
        if (Has(ua, "FBAN") || Has(ua, "FBAV") || Has(ua, "FB_IAB")) return "facebook";
        if (Has(ua, "SamsungBrowser")) return "samsung";
        if (Has(ua, "Edg/") || Has(ua, "EdgA/") || Has(ua, "EdgiOS/")) return "edge";
        if (Has(ua, "OPR/") || Has(ua, "Opera")) return "opera";
        if (Has(ua, "Firefox/") || Has(ua, "FxiOS/")) return "firefox";
        if (Has(ua, "Chrome/") || Has(ua, "CriOS/")) return "chrome";
        if (Has(ua, "Safari/")) return "safari";
        return "outro";
    }

    private static readonly (string Key, string[] Marks)[] KnownSources =
    [
        ("instagram", ["instagram", "ig"]),
        ("facebook", ["facebook", "fb", "meta"]),
        ("whatsapp", ["whatsapp", "wa.me", "wa"]),
        ("google", ["google"]),
        ("youtube", ["youtube", "youtu.be", "yt"]),
        ("tiktok", ["tiktok"]),
        ("bing", ["bing"]),
        ("linkedin", ["linkedin", "lnkd.in"]),
        ("ia", ["chatgpt", "openai", "perplexity", "gemini", "claude", "copilot"]),
    ];

    /// <summary>
    /// Origem da visita: campanha (utm_source) → site de onde veio → navegador interno do Instagram/Facebook →
    /// direto. Chaves: as de <see cref="KnownSources"/>, outra-campanha, outro-site ou direto.
    /// </summary>
    public static string Source(string? utmSource, string? referrer, string browser)
    {
        var utm = SignupAttribution.Token(utmSource);
        if (utm is not null) return Classify(utm) ?? "outra-campanha";
        var host = SignupAttribution.Referrer(referrer);
        if (host is not null) return Classify(host) ?? "outro-site";
        return browser is "instagram" or "facebook" ? browser : "direto";
    }

    private static string? Classify(string value)
    {
        var parts = value.Split('.', '-', '_');
        foreach (var (key, marks) in KnownSources)
        {
            // Marcas curtas ("ig", "fb", "wa", "yt") só valem como palavra inteira; as longas, em qualquer parte.
            if (marks.Any(m => m.Length <= 2 ? parts.Contains(m) : value.Contains(m, StringComparison.Ordinal))) return key;
        }
        return null;
    }

    public static string? Uf(string? value)
    {
        var uf = (value ?? "").Trim().ToUpperInvariant();
        if (uf.StartsWith("BR-", StringComparison.Ordinal)) uf = uf[3..];
        return Ufs.Contains(uf) ? uf : null;
    }

    public static string? Country(string? value)
    {
        var c = (value ?? "").Trim().ToUpperInvariant();
        return c.Length == 2 && c.All(ch => ch is >= 'A' and <= 'Z') ? c : null;
    }

    /// <summary>Nome da cidade só com letras, espaço, hífen e apóstrofo (até 40 caracteres); senão null.</summary>
    public static string? City(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim().Normalize(NormalizationForm.FormC);
        if (text.Length > MaxCityLength) return null;
        if (!text.All(c => char.IsLetter(c) || c is ' ' or '-' or '\'' or '’')) return null;
        while (text.Contains("  ", StringComparison.Ordinal)) text = text.Replace("  ", " ", StringComparison.Ordinal);
        return text;
    }

    public static LandingVisitorDims From(LandingVisitorRequest? visitor, string? userAgent)
    {
        var touch = visitor?.Touch;
        var browser = Browser(userAgent);
        var country = Country(visitor?.Country);
        // Estado e cidade só para o Brasil (cidade só com estado: "SP|São Paulo").
        var uf = country is null or "BR" ? Uf(visitor?.Uf) : null;
        var city = uf is null ? null : City(visitor?.City);
        return new(
            Device(userAgent, touch),
            Os(userAgent, touch),
            browser,
            Source(visitor?.UtmSource, visitor?.Referrer, browser),
            uf,
            city is null ? null : $"{uf}|{city}",
            country,
            visitor?.Returning);
    }

    /// <summary>
    /// Linhas (evento, chave) somadas em marketing_daily para um visitante. <c>v_*</c> na primeira visita da
    /// sessão; <c>s_*</c> no cadastro concluído (para a taxa de cadastro por dispositivo, origem e estado).
    /// </summary>
    public static IEnumerable<(string Event, string Key)> Rows(LandingVisitorDims dims, bool signup, int hourSaoPaulo)
    {
        if (signup)
        {
            yield return ("s_device", dims.Device);
            yield return ("s_source", dims.Source);
            if (dims.Uf is not null) yield return ("s_uf", dims.Uf);
            yield break;
        }
        yield return ("v_device", dims.Device);
        yield return ("v_os", dims.Os);
        yield return ("v_browser", dims.Browser);
        yield return ("v_source", dims.Source);
        yield return ("v_hour", Math.Clamp(hourSaoPaulo, 0, 23).ToString(System.Globalization.CultureInfo.InvariantCulture));
        yield return ("v_uf", dims.Uf ?? (dims.Country is null or "BR" ? "-" : "exterior"));
        if (dims.City is not null) yield return ("v_city", dims.City);
        if (dims.Country is not null) yield return ("v_country", dims.Country);
        if (dims.Returning is { } returning) yield return ("v_return", returning ? "voltou" : "novo");
    }

    private static bool Has(string ua, string mark) => ua.Contains(mark, StringComparison.Ordinal);
}
