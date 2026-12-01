using Catalog.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Services;

/// <summary>Evento da landing aceito pelo contador (lista fechada).</summary>
public sealed record LandingEventRequest(string? Event, string? Key = null);

/// <summary>Linha agregada da tabela marketing_daily (dia em São Paulo).</summary>
public sealed class MarketingDailyRow
{
    public DateOnly Day { get; set; }
    public string Event { get; set; } = "";
    public string Key { get; set; } = "";
    public long Count { get; set; }
}

public sealed record LandingFunnelDto(bool Enabled, int Days, IReadOnlyList<MarketingDailyRow> Rows);

/// <summary>
/// Funil da landing: contagens por dia/evento, sem cookie, IP ou identificador de pessoa (tabela aditiva
/// marketing_daily, só PostgreSQL). Eventos fora da lista são ignorados.
/// </summary>
public sealed class MarketingCounters(IServiceProvider services, TimeProvider time, ILogger<MarketingCounters> logger)
{
    public const int MaxDays = 365;

    /// <summary>Eventos e chaves aceitos (mesma lista de lib/landing-track.ts).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Allowed = new Dictionary<string, string[]>
    {
        ["visit"] = ["home", "planos", "criar-loja"],
        ["cta"] = ["criar-loja", "ver-planos", "whatsapp", "plano"],
        ["signup_step"] = ["1", "2", "3", "4"],
        ["signup_done"] = ["-"]
    };

    /// <summary>Evento e chave normalizados, ou null quando não está na lista.</summary>
    public static (string Event, string Key)? Normalize(string? evt, string? key)
    {
        var e = (evt ?? "").Trim().ToLowerInvariant();
        if (!Allowed.TryGetValue(e, out var keys)) return null;
        var k = string.IsNullOrWhiteSpace(key) ? "-" : key.Trim().ToLowerInvariant();
        return keys.Contains(k) ? (e, k) : null;
    }

    public static DateOnly TodaySaoPaulo(DateTime utcNow)
    {
        TimeZoneInfo tz;
        try { tz = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo"); }
        catch (TimeZoneNotFoundException)
        {
            try { tz = TimeZoneInfo.FindSystemTimeZoneById("E. South America Standard Time"); }
            catch (TimeZoneNotFoundException) { tz = TimeZoneInfo.CreateCustomTimeZone("BRT", TimeSpan.FromHours(-3), "BRT", "BRT"); }
        }
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), tz));
    }

    /// <summary>Soma 1 no evento de hoje. Sem banco (modo JSON) ou falha: ignora (é só estatística).</summary>
    public async Task RecordAsync(LandingEventRequest? body, CancellationToken ct = default)
    {
        if (Normalize(body?.Event, body?.Key) is not { } ev) return;
        var db = services.GetService<CatalogDbContext>();
        if (db is null) return;
        var day = TodaySaoPaulo(time.GetUtcNow().UtcDateTime);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO marketing_daily ("Day", "Event", "Key", "Count") VALUES ({day}, {ev.Event}, {ev.Key}, 1)
                ON CONFLICT ("Day", "Event", "Key") DO UPDATE SET "Count" = marketing_daily."Count" + 1
                """, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Contador da landing indisponível");
        }
    }

    public async Task<LandingFunnelDto> GetAsync(int days, CancellationToken ct = default)
    {
        days = Math.Clamp(days, 1, MaxDays);
        var db = services.GetService<CatalogDbContext>();
        if (db is null) return new(false, days, []);
        var from = TodaySaoPaulo(time.GetUtcNow().UtcDateTime).AddDays(-(days - 1));
        try
        {
            var rows = await db.Database.SqlQuery<MarketingDailyRow>($"""
                SELECT "Day", "Event", "Key", "Count" FROM marketing_daily WHERE "Day" >= {from} ORDER BY "Day"
                """).ToListAsync(ct);
            return new(true, days, rows);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Funil da landing indisponível");
            return new(false, days, []);
        }
    }
}
