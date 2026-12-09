using Catalog.Api.Data;
using Catalog.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Catalog.Api.Platform.Settings;

/// <summary>Temas sazonais da landing escolhidos pelo painel Dev.</summary>
/// <param name="Christmas">true/false = escolhido pelo Dev; null = vale o padrão do site (NEXT_PUBLIC_CHRISTMAS_THEME).</param>
/// <param name="Editable">false sem PostgreSQL (modo JSON): nada pode ser gravado.</param>
/// <param name="UpdatedAt">Quando a escolha foi gravada (UTC).</param>
public sealed record SiteSeasonalDto(bool? Christmas, bool Editable, DateTime? UpdatedAt);

/// <summary>Leitura pública (landing): só o que o site precisa.</summary>
public sealed record PublicSiteSeasonalDto(bool? Christmas);

/// <summary>Christmas null volta ao padrão do site.</summary>
public sealed record UpdateSiteSeasonalRequest(bool? Christmas);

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

    public static bool? Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "on" => true,
        "off" => false,
        _ => null,
    };

    public static string Format(bool value) => value ? "on" : "off";
}

/// <summary>
/// Liga/desliga o Natal da landing (faixa, gorro e neve) sem novo deploy. Grava a chave
/// landing.christmas em platform_settings (tabela aditiva já existente; sem coluna nova).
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
            var row = await db.PlatformSettings.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Key == SiteSeasonalRules.ChristmasKey, ct);
            var value = SiteSeasonalRules.Parse(row?.Value);
            return new SiteSeasonalDto(value, true, value is null ? null : row?.UpdatedAt);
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
        var result = new PublicSiteSeasonalDto(current.Christmas);
        cache.Set(CacheKey, result, CacheTime);
        return result;
    }

    public async Task<ServiceResult<SiteSeasonalDto>> UpdateAsync(UpdateSiteSeasonalRequest body, CancellationToken ct = default)
    {
        var db = services.GetService<CatalogDbContext>();
        if (db is null)
            return ServiceResult<SiteSeasonalDto>.Conflict("Os temas do site só podem ser alterados com PostgreSQL.");

        var row = await db.PlatformSettings.FirstOrDefaultAsync(s => s.Key == SiteSeasonalRules.ChristmasKey, ct);
        if (body.Christmas is { } on)
        {
            var now = DateTime.UtcNow;
            if (row is null)
                db.PlatformSettings.Add(new PlatformSettingEntity { Key = SiteSeasonalRules.ChristmasKey, Value = SiteSeasonalRules.Format(on), UpdatedAt = now });
            else
            {
                row.Value = SiteSeasonalRules.Format(on);
                row.UpdatedAt = now;
            }
        }
        else if (row is not null)
        {
            db.PlatformSettings.Remove(row);
        }

        await db.SaveChangesAsync(ct);
        cache.Remove(CacheKey);
        return ServiceResult<SiteSeasonalDto>.Ok(await GetAsync(ct));
    }
}
