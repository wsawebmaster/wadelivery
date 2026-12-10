using Catalog.Api.Data;
using Catalog.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Catalog.Api.Platform.Settings;

/// <summary>Temas sazonais da landing escolhidos pelo painel Dev.</summary>
/// <param name="Christmas">true/false = escolhido pelo Dev; null = vale o padrão do site (NEXT_PUBLIC_CHRISTMAS_THEME).</param>
/// <param name="Editable">false sem PostgreSQL (modo JSON): nada pode ser gravado.</param>
/// <param name="UpdatedAt">Quando a escolha do Natal foi gravada (UTC).</param>
/// <param name="NewYear">Réveillon: true/false = escolhido pelo Dev; null = padrão do site (NEXT_PUBLIC_NEWYEAR_THEME).</param>
/// <param name="NewYearUpdatedAt">Quando a escolha do Réveillon foi gravada (UTC).</param>
public sealed record SiteSeasonalDto(bool? Christmas, bool Editable, DateTime? UpdatedAt, bool? NewYear = null, DateTime? NewYearUpdatedAt = null);

/// <summary>Leitura pública (landing): só o que o site precisa.</summary>
public sealed record PublicSiteSeasonalDto(bool? Christmas, bool? NewYear = null);

/// <summary>
/// Theme + Enabled: "christmas" ou "newyear"; Enabled null volta ao padrão do site.
/// Sem Theme vale o formato antigo: só Christmas (null volta ao padrão).
/// </summary>
public sealed record UpdateSiteSeasonalRequest(bool? Christmas, string? Theme = null, bool? Enabled = null);

public interface ISiteSeasonalService
{
    Task<SiteSeasonalDto> GetAsync(CancellationToken ct = default);
    Task<PublicSiteSeasonalDto> GetPublicAsync(CancellationToken ct = default);
    Task<ServiceResult<SiteSeasonalDto>> UpdateAsync(UpdateSiteSeasonalRequest body, CancellationToken ct = default);
}

/// <summary>Regras puras do valor guardado em platform_settings.</summary>
public static class SiteSeasonalRules
{
    public const string ChristmasKey = "landing.christmas";
    public const string NewYearKey = "landing.newyear";

    public static bool? Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "on" => true,
        "off" => false,
        _ => null,
    };

    public static string Format(bool value) => value ? "on" : "off";

    /// <summary>Chave e valor a gravar (null = apagar, volta ao padrão); Key null = tema desconhecido.</summary>
    public static (string? Key, bool? Value) ResolveUpdate(UpdateSiteSeasonalRequest body)
    {
        if (string.IsNullOrWhiteSpace(body.Theme)) return (ChristmasKey, body.Christmas);
        return body.Theme.Trim().ToLowerInvariant() switch
        {
            "christmas" => (ChristmasKey, body.Enabled),
            "newyear" => (NewYearKey, body.Enabled),
            _ => (null, null),
        };
    }

    /// <summary>
    /// Um tema por vez: ligar um tema desliga o outro na mesma gravação (devolve a chave a gravar como "off").
    /// Desligar ou voltar ao padrão não mexe no outro.
    /// </summary>
    public static string? KeyToTurnOff(string key, bool? value) => value != true
        ? null
        : key == ChristmasKey ? NewYearKey : key == NewYearKey ? ChristmasKey : null;
}

/// <summary>
/// Liga/desliga os temas da landing (Natal e Réveillon) sem novo deploy. Grava as chaves
/// landing.christmas / landing.newyear em platform_settings (tabela aditiva já existente; sem coluna nova).
/// A leitura pública fica 60 s em cache e é limpa a cada gravação.
/// </summary>
public sealed class SiteSeasonalService(IServiceProvider services, IMemoryCache cache) : ISiteSeasonalService
{
    private const string CacheKey = "site-seasonal:public";
    private static readonly TimeSpan CacheTime = TimeSpan.FromSeconds(60);

    public async Task<SiteSeasonalDto> GetAsync(CancellationToken ct = default)
    {
        var db = services.GetService<CatalogDbContext>();
        if (db is null) return new SiteSeasonalDto(null, false, null);
        try
        {
            var rows = await db.PlatformSettings.AsNoTracking()
                .Where(s => s.Key == SiteSeasonalRules.ChristmasKey || s.Key == SiteSeasonalRules.NewYearKey)
                .ToDictionaryAsync(s => s.Key, ct);
            rows.TryGetValue(SiteSeasonalRules.ChristmasKey, out var christmasRow);
            rows.TryGetValue(SiteSeasonalRules.NewYearKey, out var newYearRow);
            var christmas = SiteSeasonalRules.Parse(christmasRow?.Value);
            var newYear = SiteSeasonalRules.Parse(newYearRow?.Value);
            return new SiteSeasonalDto(
                christmas, true, christmas is null ? null : christmasRow?.UpdatedAt,
                newYear, newYear is null ? null : newYearRow?.UpdatedAt);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Tabela ainda não criada (boot parcial): vale o padrão do site.
            return new SiteSeasonalDto(null, true, null);
        }
    }

    public async Task<PublicSiteSeasonalDto> GetPublicAsync(CancellationToken ct = default)
    {
        if (cache.TryGetValue(CacheKey, out PublicSiteSeasonalDto? cached) && cached is not null) return cached;
        var current = await GetAsync(ct);
        var result = new PublicSiteSeasonalDto(current.Christmas, current.NewYear);
        cache.Set(CacheKey, result, CacheTime);
        return result;
    }

    public async Task<ServiceResult<SiteSeasonalDto>> UpdateAsync(UpdateSiteSeasonalRequest body, CancellationToken ct = default)
    {
        var db = services.GetService<CatalogDbContext>();
        if (db is null)
            return ServiceResult<SiteSeasonalDto>.Conflict("Os temas do site só podem ser alterados com PostgreSQL.");

        var (key, value) = SiteSeasonalRules.ResolveUpdate(body);
        if (key is null)
            return ServiceResult<SiteSeasonalDto>.Invalid("Tema desconhecido: use christmas ou newyear.");

        var now = DateTime.UtcNow;
        var row = await db.PlatformSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (value is { } on)
            Upsert(db, row, key, on, now);
        else if (row is not null)
            db.PlatformSettings.Remove(row);

        // Ligar o Natal desliga o Réveillon e vice-versa (com os dois ligados a landing só mostrava o Réveillon).
        if (SiteSeasonalRules.KeyToTurnOff(key, value) is { } otherKey)
        {
            var other = await db.PlatformSettings.FirstOrDefaultAsync(s => s.Key == otherKey, ct);
            if (other is null || SiteSeasonalRules.Parse(other.Value) != false)
                Upsert(db, other, otherKey, false, now);
        }

        await db.SaveChangesAsync(ct);
        cache.Remove(CacheKey);
        return ServiceResult<SiteSeasonalDto>.Ok(await GetAsync(ct));
    }

    private static void Upsert(CatalogDbContext db, PlatformSettingEntity? row, string key, bool on, DateTime now)
    {
        if (row is null)
        {
            db.PlatformSettings.Add(new PlatformSettingEntity { Key = key, Value = SiteSeasonalRules.Format(on), UpdatedAt = now });
            return;
        }
        row.Value = SiteSeasonalRules.Format(on);
        row.UpdatedAt = now;
    }
}
