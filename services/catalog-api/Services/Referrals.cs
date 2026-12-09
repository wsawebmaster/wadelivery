using System.Text.Json;
using Catalog.Api.Data;
using Catalog.Api.Models;
using Catalog.Api.Platform;
using Catalog.Api.Platform.Billing;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Services;

/// <summary>Loja indicada, como o lojista (sem dados de contato) e o painel Dev a veem.</summary>
public sealed record ReferralItemDto(
    Guid Id,
    string Name,
    string Status,
    DateTime CreatedAt,
    DateTime? RewardedAt,
    bool Suspect = false,
    int? StoreId = null);

public sealed record StoreReferralsDto(
    bool Enabled,
    string? Link,
    int Total,
    int Paid,
    int CreditsPending,
    int CreditsApplied,
    IReadOnlyList<ReferralItemDto> Referrals,
    bool RequiresPayment = false);

public sealed record PlatformReferralsDto(
    Guid? ReferredById,
    string? ReferredByName,
    bool Suspect,
    string? CanRewardError,
    IReadOnlyList<ReferralItemDto> Referrals);

/// <summary>
/// "Indique e ganhe": regras puras. A loja indicada fica qualificada quando tem um pagamento não estornado
/// com valor &gt; 0 (manual ou Asaas) — calculado na leitura, sem gancho no fluxo de pagamento. O crédito
/// (1 mês grátis) é aplicado pelo painel Dev; vale enquanto o lançamento de recompensa não for estornado.
/// </summary>
public static class ReferralRules
{
    public const string InTrial = "em-teste";
    public const string AwaitingPayment = "aguardando-pagamento";
    public const string CreditPending = "credito-pendente";
    public const string CreditApplied = "credito-aplicado";
    public const string Lost = "perdida";
    public const string RewardAction = "referral.reward";
    public const string RewardMethod = "outro";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static List<PlatformPaymentDto> Payments(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<PlatformPaymentDto>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>Indicada pagou ao menos uma mensalidade de verdade (R$ 0 e estornados não contam).</summary>
    public static bool IsQualified(IEnumerable<PlatformPaymentDto> payments) =>
        payments.Any(p => p.ReversedAt is null && p.Amount > 0);

    /// <summary>
    /// O link "Indique e ganhe" só é exibido para a loja que já pagou ao menos uma mensalidade de verdade
    /// (mesma regra da indicada qualificada: não estornado e valor &gt; 0; créditos de R$ 0 não contam).
    /// </summary>
    public static bool CanShareLink(IEnumerable<PlatformPaymentDto> payments) => IsQualified(payments);

    /// <summary>Crédito aplicado = marcado na indicada e o lançamento de recompensa de quem indicou não estornado.</summary>
    public static bool IsRewarded(DateTime? rewardedAt, string? rewardPaymentId, IEnumerable<PlatformPaymentDto> referrerPayments)
    {
        if (rewardedAt is null) return false;
        if (string.IsNullOrEmpty(rewardPaymentId)) return true;
        var payment = referrerPayments.FirstOrDefault(p => p.Id == rewardPaymentId);
        return payment is null || payment.ReversedAt is null;
    }

    public static string Status(PlatformStoreEntity referred, bool qualified, bool rewarded, DateTime nowUtc)
    {
        if (rewarded) return CreditApplied;
        if (qualified) return CreditPending;
        if (!referred.Active || referred.DeletedAt is not null || referred.AbandonedAt is not null) return Lost;
        if (referred.Courtesy && (referred.CourtesyUntil is null || referred.CourtesyUntil > nowUtc)) return InTrial;
        return AwaitingPayment;
    }

    /// <summary>Null = pode receber o crédito; senão o motivo. Em teste/cortesia não: o pagamento encerraria a cortesia.</summary>
    /// Loja protegida (Fabin) participa como as demais: o lançamento de R$ 0 só avança o vencimento, e ela segue
    /// fora da rotina de cobrança/bloqueio (o Asaas só entra se o Dev ligou nela).
    public static string? CanReward(PlatformStoreEntity referrer, DateTime nowUtc)
    {
        if (!referrer.Active || referrer.DeletedAt is not null)
            return "A loja que indicou está inativa. O crédito continua pendente.";
        if (referrer.Courtesy || PlanCatalog.IsFreeSignupPlan(referrer.Plan) || referrer.MonthlyFee <= 0)
            return "A loja que indicou ainda está em teste ou cortesia: aplique quando ela estiver num plano pago. O crédito continua pendente.";
        return null;
    }
}

/// <summary>Leitura das indicações (lojista e painel Dev) e aplicação do crédito pelo Dev.</summary>
public sealed class ReferralService(
    IServiceProvider services,
    IConfiguration configuration,
    IPlatformBillingService billing,
    IPlatformAuditLog audit,
    TimeProvider clock,
    ILogger<ReferralService> logger)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private CatalogDbContext? Db => services.GetService<CatalogDbContext>();

    /// <summary>
    /// Loja da plataforma que indicou, a partir do slug do link. Só loja ativa e não excluída (a Fabin inclusive).
    /// Qualquer problema devolve null: a indicação nunca impede o cadastro.
    /// </summary>
    public async Task<Guid?> ResolveReferrerAsync(string? slug, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(slug) || Db is not { } db) return null;
            var resolver = services.GetService<TenantResolverService>();
            if (resolver is null || await resolver.ResolveAsync(slug, ct) is not { } tenant) return null;
            var referrer = await db.PlatformStores.AsNoTracking()
                .Where(p => p.StoreId == tenant.StoreId && p.Active && p.DeletedAt == null)
                .Select(p => (Guid?)p.Id)
                .FirstOrDefaultAsync(ct);
            return referrer;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Indicação ignorada: não foi possível conferir o link");
            return null;
        }
    }

    private async Task<List<ReferralItemDto>> ListReferredAsync(CatalogDbContext db, PlatformStoreEntity referrer, CancellationToken ct)
    {
        var referred = await db.PlatformStores.AsNoTracking()
            .Where(p => p.ReferredByStoreId == referrer.Id)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync(ct);
        var referrerPayments = ReferralRules.Payments(referrer.PaymentsJson);
        var now = Now;
        return referred.Select(r =>
        {
            var qualified = ReferralRules.IsQualified(ReferralRules.Payments(r.PaymentsJson));
            var rewarded = ReferralRules.IsRewarded(r.ReferralRewardedAt, r.ReferralRewardPaymentId, referrerPayments);
            return new ReferralItemDto(r.Id, r.Name, ReferralRules.Status(r, qualified, rewarded, now),
                r.CreatedAt, rewarded ? r.ReferralRewardedAt : null, r.ReferralSuspect == true, r.StoreId);
        }).ToList();
    }

    /// <summary>
    /// Painel do lojista: link e indicadas (sem contato). Sem registro na plataforma, sem slug ou sem nenhum
    /// pagamento (<see cref="ReferralRules.CanShareLink"/>): desligado, sem o link (<c>RequiresPayment</c> = aviso no painel).
    /// </summary>
    public async Task<StoreReferralsDto> GetForStoreAsync(int tenantStoreId, CancellationToken ct)
    {
        var off = new StoreReferralsDto(false, null, 0, 0, 0, 0, []);
        if (Db is not { } db) return off;
        var referrer = await db.PlatformStores.AsNoTracking().FirstOrDefaultAsync(p => p.StoreId == tenantStoreId, ct);
        if (referrer is null) return off;
        // Ainda sem pagamento: sem o link; o painel mostra que a indicação libera no primeiro pagamento.
        if (!ReferralRules.CanShareLink(ReferralRules.Payments(referrer.PaymentsJson)))
            return off with { RequiresPayment = true };
        var slug = await db.Stores.AsNoTracking().Where(s => s.Id == tenantStoreId).Select(s => s.Slug).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(slug)) return off;
        var baseUrl = (configuration["PublicApp:BaseUrl"] ?? "https://wadelivery.com.br").TrimEnd('/');
        var code = Uri.EscapeDataString(slug);
        var link = $"{baseUrl}/?indicacao={code}&utm_source=indicacao&utm_campaign=ind-{code}";
        var items = await ListReferredAsync(db, referrer, ct);
        return new StoreReferralsDto(true, link, items.Count,
            items.Count(i => i.Status is ReferralRules.CreditPending or ReferralRules.CreditApplied),
            items.Count(i => i.Status == ReferralRules.CreditPending),
            items.Count(i => i.Status == ReferralRules.CreditApplied),
            items.Select(i => i with { StoreId = null, Suspect = false }).ToList());
    }

    /// <summary>Painel Dev: quem indicou esta loja e as lojas que ela indicou.</summary>
    public async Task<ServiceResult<PlatformReferralsDto>> GetForPlatformAsync(Guid platformStoreId, CancellationToken ct)
    {
        if (Db is not { } db) return ServiceResult<PlatformReferralsDto>.Ok(new(null, null, false, null, []));
        var store = await db.PlatformStores.AsNoTracking().FirstOrDefaultAsync(p => p.Id == platformStoreId, ct);
        if (store is null) return ServiceResult<PlatformReferralsDto>.NotFound("Loja não encontrada.");
        string? referredByName = null;
        if (store.ReferredByStoreId is { } byId)
            referredByName = await db.PlatformStores.AsNoTracking().Where(p => p.Id == byId).Select(p => p.Name).FirstOrDefaultAsync(ct);
        var items = await ListReferredAsync(db, store, ct);
        return ServiceResult<PlatformReferralsDto>.Ok(new(store.ReferredByStoreId, referredByName, store.ReferralSuspect == true,
            ReferralRules.CanReward(store, Now), items));
    }

    /// <summary>
    /// Aplica 1 mês grátis em quem indicou: lançamento de R$ 0 (1 mês) pelo registro manual que já existe — o
    /// vencimento avança e, com Asaas, a fatura em aberto é quitada pelo espelho do pagamento manual.
    /// </summary>
    public async Task<ServiceResult<PlatformReferralsDto>> RewardAsync(Guid referrerId, Guid referredId, string actor, CancellationToken ct)
    {
        if (Db is not { } db) return ServiceResult<PlatformReferralsDto>.Invalid("Indicações precisam do banco PostgreSQL.");
        var referrer = await db.PlatformStores.AsNoTracking().FirstOrDefaultAsync(p => p.Id == referrerId, ct);
        var referred = await db.PlatformStores.AsNoTracking().FirstOrDefaultAsync(p => p.Id == referredId, ct);
        if (referrer is null || referred is null || referred.ReferredByStoreId != referrerId)
            return ServiceResult<PlatformReferralsDto>.NotFound("Indicação não encontrada.");
        if (!ReferralRules.IsQualified(ReferralRules.Payments(referred.PaymentsJson)))
            return ServiceResult<PlatformReferralsDto>.Invalid("A loja indicada ainda não pagou a primeira mensalidade.");
        if (ReferralRules.IsRewarded(referred.ReferralRewardedAt, referred.ReferralRewardPaymentId, ReferralRules.Payments(referrer.PaymentsJson)))
            return ServiceResult<PlatformReferralsDto>.Conflict("O crédito desta indicação já foi aplicado.");
        if (ReferralRules.CanReward(referrer, Now) is { } error)
            return ServiceResult<PlatformReferralsDto>.Invalid(error);

        var before = ReferralRules.Payments(referrer.PaymentsJson).Select(p => p.Id).ToHashSet();
        var note = $"Indicação: {referred.Name}";
        var result = await billing.RegisterPaymentAsync(referrerId, new RegisterPlatformPaymentRequest
        {
            Amount = 0,
            Months = 1,
            Method = ReferralRules.RewardMethod,
            Note = note.Length > BillingRequestValidator.MaxNoteLength ? note[..BillingRequestValidator.MaxNoteLength] : note
        }, ct);
        if (!result.Succeeded)
            return ServiceResult<PlatformReferralsDto>.Invalid(result.Error ?? "Não foi possível aplicar o crédito.");
        var paymentId = result.Value!.Payments.FirstOrDefault(p => p.Id is not null && !before.Contains(p.Id))?.Id;

        // Relido depois do pagamento: o registro da cobrança usa o mesmo contexto e pode ter limpado o rastreamento.
        var target = await db.PlatformStores.FirstAsync(p => p.Id == referredId, ct);
        target.ReferralRewardedAt = Now;
        target.ReferralRewardPaymentId = paymentId;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(actor, ReferralRules.RewardAction, referrerId, referrer.StoreId,
            new { referred = referredId, referredName = referred.Name, paymentId }, ct);
        return await GetForPlatformAsync(referrerId, ct);
    }
}
