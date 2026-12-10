using Catalog.Api.Data;
using Catalog.Api.MultiTenancy;
using Catalog.Api.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Catalog.Api.Services;

/// <summary>Atividade de uma loja para o painel da plataforma.</summary>
public sealed record PlatformStoreActivityDto(
    Guid PlatformStoreId,
    int? StoreId,
    long Orders30d,
    long OrdersTotal,
    DateTime? LastOrderAt,
    long MenuViews30d,
    int OwnProducts,
    int SampleProducts,
    bool OwnerLoggedIn,
    // Checklist "Complete sua loja" (store_onboarding). Nulos = o painel novo ainda não enviou progresso.
    int? OnboardingDone = null,
    int? OnboardingTotal = null,
    string? OnboardingFirstPending = null,
    DateTime? OnboardingCompletedAt = null,
    // Plano por volume: pedidos do mês-calendário (sem cancelados) e limite (null = sem limite).
    long OrdersThisMonth = 0,
    int? OrderLimit = null,
    // Uso comparado ao limite (Teste Grátis: pedidos do teste; pagos: do mês) e fim do teste.
    long? PlanOrders = null,
    DateTime? TrialEndsAt = null);

/// <summary>Pedidos (sem cancelados) de uma loja no período escolhido no painel Dev.</summary>
public sealed record PlatformStoreOrderCountDto(Guid PlatformStoreId, long Orders);

/// <summary>Pedidos por loja num período de dias de São Paulo (inclusive). <c>Available</c> = false sem banco de pedidos.</summary>
public sealed record PlatformOrderCountsDto(string From, string To, bool Available, IReadOnlyList<PlatformStoreOrderCountDto> Items);

/// <summary>Período de dias (São Paulo) pedido pelo painel Dev: datas yyyy-MM-dd, from ≤ to, até 2 anos, sem futuro.</summary>
public static class OrderCountRange
{
    public const int MaxDays = 731;

    /// <summary>Null = válido; senão a mensagem de erro.</summary>
    public static string? Parse(string? from, string? to, DateOnly todaySp, out DateOnly start, out DateOnly end)
    {
        start = end = todaySp;
        var fmt = System.Globalization.CultureInfo.InvariantCulture;
        if (!DateOnly.TryParseExact(from ?? "", "yyyy-MM-dd", fmt, System.Globalization.DateTimeStyles.None, out start)
            || !DateOnly.TryParseExact(to ?? "", "yyyy-MM-dd", fmt, System.Globalization.DateTimeStyles.None, out end))
            return "Informe as datas no formato AAAA-MM-DD.";
        if (start > end) return "A data inicial precisa ser anterior ou igual à final.";
        if (start > todaySp) return "A data inicial não pode ser no futuro.";
        if (end > todaySp) end = todaySp;
        if (end.DayNumber - start.DayNumber + 1 > MaxDays) return "Escolha um período de até 2 anos.";
        return null;
    }
}

/// <summary>
/// Visão consolidada das lojas (pedidos, acessos ao cardápio, produtos próprios, acesso do dono).
/// Pedidos: uma consulta agrupada no banco de pedidos. Produtos: contados por loja num escopo
/// com o tenant definido (products tem RLS). Cache de 2 minutos.
/// </summary>
public sealed class PlatformOverviewService(
    IServiceScopeFactory scopes,
    TrafficStatsService traffic,
    IMemoryCache cache)
{
    private const string CacheKey = "platform-overview";

    public void Invalidate() => cache.Remove(CacheKey);

    /// <summary>Pedidos (sem cancelados) de cada loja nos dias [from, to] de São Paulo. Cache de 60 s por período.</summary>
    public async Task<PlatformOrderCountsDto> GetOrderCountsAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var key = $"platform-order-counts:{from:yyyy-MM-dd}:{to:yyyy-MM-dd}";
        if (cache.TryGetValue(key, out PlatformOrderCountsDto? cached) && cached is not null) return cached;

        using var scope = scopes.CreateScope();
        var platform = await scope.ServiceProvider.GetRequiredService<IPlatformStoreReader>().ListAsync(ct);
        var stats = scope.ServiceProvider.GetService<StoreStatsService>();
        var available = stats?.IsAvailable == true;
        var (fromUtc, toUtc) = PlanCatalog.SaoPauloDaysUtc(from, to);
        var counts = available ? await stats!.CountOrdersByStoreInRangeAsync(fromUtc, toUtc, ct) : new();
        var items = platform
            .Select(p => new PlatformStoreOrderCountDto(p.Id, p.StoreId is int id && counts.TryGetValue(id, out var n) ? n : 0))
            .ToList();
        var result = new PlatformOrderCountsDto(from.ToString("yyyy-MM-dd"), to.ToString("yyyy-MM-dd"), available, items);
        cache.Set(key, result, TimeSpan.FromSeconds(60));
        return result;
    }

    public async Task<List<PlatformStoreActivityDto>> GetAsync(CancellationToken ct = default)
    {
        if (cache.TryGetValue(CacheKey, out List<PlatformStoreActivityDto>? cached) && cached is not null)
            return cached;

        using var scope = scopes.CreateScope();
        var platform = await scope.ServiceProvider.GetRequiredService<IPlatformStoreReader>().ListAsync(ct);
        var stats = scope.ServiceProvider.GetService<StoreStatsService>();
        var orders = stats is null ? new() : await stats.CountOrdersByStoreAsync(ct);
        var onboarding = await scope.ServiceProvider.GetRequiredService<StoreOnboardingService>().LoadAllAsync(ct);
        var (monthFrom, monthTo) = PlanCatalog.CurrentMonthUtc(DateTime.UtcNow);
        var monthOrders = stats is null ? new() : await stats.CountOrdersByStoreInRangeAsync(monthFrom, monthTo, ct);
        var protectedIds = scope.ServiceProvider.GetService<BillingOptions>()?.Protected ?? new HashSet<int> { 1 };

        var result = new List<PlatformStoreActivityDto>(platform.Count);
        foreach (var p in platform)
        {
            var (own, samples) = p.StoreId is int sid && sid > 0 ? await CountProductsAsync(sid, ct) : (0, 0);
            var (o30, oTotal, last) = p.StoreId is int id && orders.TryGetValue(id, out var o) ? o : (0L, 0L, (DateTime?)null);
            var views = p.StoreId is int vid && vid > 0 ? traffic.GetStorePageviews(vid, 30).Last30d : 0;
            var onb = p.StoreId is int oid && onboarding.TryGetValue(oid, out var row) ? row : null;
            var month = p.StoreId is int mid && monthOrders.TryGetValue(mid, out var m) ? m : 0L;
            var isProtected = p.StoreId is int pid && protectedIds.Contains(pid);
            var now = DateTime.UtcNow;
            var inTrial = !isProtected && PlanCatalog.TrialActive(p.Plan, p.Courtesy, p.CourtesyUntil, now);
            long? planOrders = month;
            if (inTrial && stats is not null && p.StoreId is int tid)
                planOrders = await stats.CountStoreOrdersInRangeAsync(tid, PlanCatalog.TrialStartUtc(p.CourtesyUntil!.Value), now, ct);
            result.Add(new PlatformStoreActivityDto(p.Id, p.StoreId, o30, oTotal, last, views, own, samples, p.LastAccessAt is not null,
                onb?.DoneCount, onb?.TotalSteps, onb?.FirstPendingStep, onb?.CompletedAt,
                month, PlanCatalog.LimitFor(p.Plan, isProtected), planOrders, inTrial ? p.CourtesyUntil : null));
        }

        cache.Set(CacheKey, result, TimeSpan.FromMinutes(2));
        return result;
    }

    private async Task<(int Own, int Samples)> CountProductsAsync(int storeId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetService<CatalogDbContext>();
        if (db is null) return (0, 0);
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetStoreId(storeId);
        var products = await db.Products.AsNoTracking()
            .Where(p => p.StoreId == storeId)
            .Select(p => new { p.Name, p.ImageUrl })
            .ToListAsync(ct);
        var samples = products.Count(p => SampleCatalog.IsSampleProduct(p.Name, p.ImageUrl));
        return (products.Count - samples, samples);
    }
}
