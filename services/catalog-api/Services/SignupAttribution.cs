using System.Text;
using Catalog.Api.Models;

namespace Catalog.Api.Services;

/// <summary>Origem do cadastro (marketing): UTM da campanha, site de onde veio e "Como conheceu?".</summary>
public sealed record SignupOrigin(string? UtmSource, string? UtmMedium, string? UtmCampaign, string? Referrer, string? HowFound);

/// <summary>
/// Normaliza a origem enviada pelo formulário de cadastro. Tudo é opcional e vem do navegador, então
/// só passa texto curto e previsível: identificadores em minúsculas (letras, números, <c>-_.</c>), o
/// domínio de origem sem o caminho e "Como conheceu?" de uma lista fechada.
/// </summary>
public static class SignupAttribution
{
    public const int MaxTokenLength = 60;
    public const int MaxReferrerLength = 100;

    /// <summary>Respostas aceitas para "Como conheceu o WaDelivery?" (mesma lista de lib/attribution.ts).</summary>
    public static readonly IReadOnlyList<string> HowFoundOptions =
        ["instagram", "facebook", "google", "indicacao", "whatsapp", "youtube-tiktok", "outro"];

    /// <summary>Domínios do próprio WaDelivery: navegação interna não é origem.</summary>
    private static readonly string[] OwnHosts = ["wadelivery.com.br", "localhost", "127.0.0.1"];

    public static SignupOrigin From(CriarLojaRequest request) => new(
        Token(request.OrigemUtmSource),
        Token(request.OrigemUtmMedium),
        Token(request.OrigemUtmCampaign),
        Referrer(request.OrigemSite),
        HowFound(request.ComoConheceu));

    /// <summary>"Instagram Ads" → "instagram-ads"; caracteres fora de [a-z0-9-_.] somem; vazio → null.</summary>
    public static string? Token(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var sb = new StringBuilder();
        foreach (var raw in RemoveAccents(value.Trim().ToLowerInvariant()))
        {
            var c = char.IsWhiteSpace(raw) || raw == '+' ? '-' : raw;
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_' or '.') sb.Append(c);
            if (sb.Length >= MaxTokenLength) break;
        }
        var text = sb.ToString().Trim('-', '.', '_');
        while (text.Contains("--", StringComparison.Ordinal)) text = text.Replace("--", "-", StringComparison.Ordinal);
        return text.Length == 0 ? null : text;
    }

    /// <summary>"https://www.instagram.com/p/x?y" → "instagram.com". Endereço inválido ou do próprio site → null.</summary>
    public static string? Referrer(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var raw = value.Trim();
        if (!raw.Contains("://", StringComparison.Ordinal)) raw = "https://" + raw;
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        if (host.StartsWith("m.", StringComparison.Ordinal)) host = host[2..];
        if (host.StartsWith("l.", StringComparison.Ordinal) || host.StartsWith("lm.", StringComparison.Ordinal))
            host = host[(host.IndexOf('.') + 1)..]; // l.instagram.com / lm.facebook.com (links externos)
        if (host.Length == 0 || host.Length > MaxReferrerLength) return null;
        if (host.Any(c => !(c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '.'))) return null;
        if (OwnHosts.Any(own => host == own || host.EndsWith("." + own, StringComparison.Ordinal))) return null;
        if (host.EndsWith(".vercel.app", StringComparison.Ordinal) && host.Contains("wadelivery", StringComparison.Ordinal)) return null;
        return host;
    }

    public static string? HowFound(string? value)
    {
        var token = Token(value);
        return token is not null && HowFoundOptions.Contains(token) ? token : null;
    }

    private static string RemoveAccents(string text)
    {
        var normalized = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
