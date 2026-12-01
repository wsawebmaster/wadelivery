using Catalog.Api.Models;
using Catalog.Api.Repositories;
using Catalog.Api.Services;

namespace Catalog.Api.Platform.Billing;

/// <summary>Casos de uso da cobrança recorrente das lojas (painel da plataforma e rotina periódica).</summary>
public interface IPlatformBillingService
{
    Task<ServiceResult<PlatformStoreDto>> RegisterPaymentAsync(Guid storeId, RegisterPlatformPaymentRequest request, CancellationToken ct = default);
    Task<ServiceResult<PlatformStoreDto>> ReversePaymentAsync(Guid storeId, string paymentId, ReversePlatformPaymentRequest request, CancellationToken ct = default);
    Task<ServiceResult<PlatformStoreDto>> UpdatePlanAsync(Guid storeId, UpdatePlatformBillingRequest request, CancellationToken ct = default);
    Task<ServiceResult<PlatformStoreDto>> SetBlockedAsync(Guid storeId, bool blocked, CancellationToken ct = default);
    /// <summary>Lembrete enviado (WhatsApp): grava na auditoria e marca a data do último lembrete.</summary>
    Task<ServiceResult<bool>> RecordReminderAsync(Guid storeId, string actor, string? note, CancellationToken ct = default);
    /// <summary>Reavalia todas as lojas (fim do teste, atraso, bloqueio, reajuste). Retorna quantas mudaram.</summary>
    Task<int> EvaluateAllAsync(CancellationToken ct = default);
    /// <summary>Situação da mensalidade e do plano para o aviso no painel do lojista (tenant).</summary>
    /// <param name="ordersThisMonth">Pedidos da loja no mês-calendário; null = contar pelo IStoreOrderCounter (se houver).</param>
    Task<object> GetStoreNoticeAsync(int tenantStoreId, CancellationToken ct = default, long? ordersThisMonth = null);
    /// <summary>Plataforma aplica um plano do PlanCatalog (mensalidade e vencimento) e limpa o pedido de upgrade.</summary>
    Task<ServiceResult<PlatformStoreDto>> ChangePlanAsync(Guid storeId, string? planId, string actor, CancellationToken ct = default);
    /// <summary>Lojista pede um plano pago (a plataforma ativa). Nada é cobrado até a plataforma aplicar.</summary>
    Task<ServiceResult<PlatformStoreDto>> RequestPlanAsync(int tenantStoreId, string? planId, string actor, CancellationToken ct = default);
}

public sealed class PlatformBillingService(
    IPlatformStoreReader stores,
    IPlatformBillingRepository billing,
    BillingOptions options,
    TimeProvider clock,
    IPlatformAuditLog audit,
    IStoreOrderCounter? orders = null,
    Payments.IAutoBillingService? autoBilling = null) : IPlatformBillingService
{
    public const string ReminderAction = "reminder.whatsapp";
    /// <summary>Teste Grátis encerrado antes do prazo por ter chegado a 30 pedidos.</summary>
    public const string TrialOrdersAction = "billing.trial-orders";
    public const string PlanChangeAction = "plan.change";
    public const string PlanRequestAction = "plan.request";

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<ServiceResult<PlatformStoreDto>> RegisterPaymentAsync(Guid storeId, RegisterPlatformPaymentRequest request, CancellationToken ct = default)
    {
        var before = (await stores.GetAsync(storeId, ct))?.Payments.Select(p => p.Id).ToHashSet() ?? [];
        var result = await ChangeAsync(BillingRequestValidator.Validate(request), () => billing.RegisterPaymentAsync(storeId, request, ct), storeId, ct);
        // Cobrança automática: a fatura em aberto no Asaas passa a constar como recebida (sem cobrar de novo).
        if (result.Succeeded && autoBilling is { IsActive: true }
            && result.Value!.Payments.FirstOrDefault(p => p.Id is not null && !before.Contains(p.Id)) is { Id: { } newId })
        {
            await autoBilling.MirrorManualPaymentAsync(storeId, newId, ct);
            if (await stores.GetAsync(storeId, ct) is { } current) return ServiceResult<PlatformStoreDto>.Ok(current);
        }
        return result;
    }

    public async Task<ServiceResult<PlatformStoreDto>> UpdatePlanAsync(Guid storeId, UpdatePlatformBillingRequest request, CancellationToken ct = default)
    {
        // A mensalidade já gravada continua aceita mesmo fora dos múltiplos de R$ 0,50.
        var stored = (await stores.GetAsync(storeId, ct))?.MonthlyFee;
        return await ChangeAsync(BillingRequestValidator.Validate(request, stored), () => billing.UpdateBillingAsync(storeId, request, ct), storeId, ct);
    }

    public async Task<ServiceResult<PlatformStoreDto>> ReversePaymentAsync(Guid storeId, string paymentId, ReversePlatformPaymentRequest request, CancellationToken ct = default)
    {
        try
        {
            var result = await ChangeAsync(BillingRequestValidator.Validate(request),
                () => billing.ReversePaymentAsync(storeId, paymentId, request.Reason, ct), storeId, ct);
            // Pagamento manual espelhado no Asaas: a fatura volta a ficar em aberto lá também.
            if (result.Succeeded && autoBilling is { IsActive: true })
            {
                await autoBilling.UndoManualMirrorAsync(storeId, paymentId, ct);
                if (await stores.GetAsync(storeId, ct) is { } current) return ServiceResult<PlatformStoreDto>.Ok(current);
            }
            return result;
        }
        catch (KeyNotFoundException ex)
        {
            return ServiceResult<PlatformStoreDto>.NotFound(ex.Message);
        }
    }

    public async Task<ServiceResult<PlatformStoreDto>> SetBlockedAsync(Guid storeId, bool blocked, CancellationToken ct = default)
    {
        var updated = await billing.SetBlockedAsync(storeId, blocked, options, ct);
        return updated is null ? ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound) : ServiceResult<PlatformStoreDto>.Ok(updated);
    }

    public async Task<ServiceResult<bool>> RecordReminderAsync(Guid storeId, string actor, string? note, CancellationToken ct = default)
    {
        var store = await stores.GetAsync(storeId, ct);
        if (store is null) return ServiceResult<bool>.NotFound(ServiceResultHttp.StoreNotFound);
        var trimmed = note is { Length: > BillingRequestValidator.MaxReminderNoteLength } n ? n[..BillingRequestValidator.MaxReminderNoteLength] : note;
        await audit.LogAsync(actor, ReminderAction, storeId, store.StoreId, new { note = trimmed }, ct);
        await billing.MarkReminderAsync(storeId, Now, ct);
        return ServiceResult<bool>.NoContent();
    }

    public async Task<int> EvaluateAllAsync(CancellationToken ct = default)
    {
        var ended = await EndTrialsByOrdersAsync(null, ct);
        return ended + await billing.EvaluateBillingAsync(Now, options, ct);
    }

    /// <summary>
    /// Teste Grátis: 15 dias ou 30 pedidos, o que vier primeiro. Quem chegou aos 30 pedidos tem o
    /// teste encerrado agora (CourtesyUntil = agora); a reavaliação passa a loja para o Essencial.
    /// Lojas protegidas (Fabin) ficam de fora. Sem contador de pedidos (modo JSON) só vale o prazo.
    /// </summary>
    private async Task<int> EndTrialsByOrdersAsync(int? onlyStoreId, CancellationToken ct)
    {
        if (orders is null) return 0;
        var now = Now;
        var trials = (await stores.ListAsync(ct)).Where(p =>
            p.StoreId is int sid && sid > 0 && (onlyStoreId is null || sid == onlyStoreId)
            && !options.Protected.Contains(sid)
            && PlanCatalog.TrialActive(p.Plan, p.Courtesy, p.CourtesyUntil, now)).ToList();
        var ended = 0;
        foreach (var p in trials)
        {
            var count = await orders.CountStoreOrdersInRangeAsync(p.StoreId!.Value, PlanCatalog.TrialStartUtc(p.CourtesyUntil!.Value), now, ct);
            if (!PlanCatalog.TrialReachedOrderLimit(count)) continue;
            if (await billing.UpdateBillingAsync(p.Id, new UpdatePlatformBillingRequest { CourtesyUntil = now }, ct) is null) continue;
            await audit.LogAsync(PlatformAuditService.SystemActor, TrialOrdersAction, p.Id, p.StoreId,
                new { orders = count, limit = PlanCatalog.TrialOrderLimit }, ct);
            ended++;
        }
        return ended;
    }

    public async Task<ServiceResult<PlatformStoreDto>> ChangePlanAsync(Guid storeId, string? planId, string actor, CancellationToken ct = default)
    {
        var plan = PlanCatalog.Find(planId);
        if (plan is null) return ServiceResult<PlatformStoreDto>.Invalid("Plano inválido.");
        var before = await stores.GetAsync(storeId, ct);
        if (before is null) return ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound);
        var result = await ChangeAsync(null, () => billing.SetPlanAsync(storeId, plan, Now, ct), storeId, ct);
        if (result.Succeeded)
            await audit.LogAsync(actor, PlanChangeAction, storeId, before.StoreId,
                new { from = before.Plan, to = plan.Id, monthlyFee = plan.MonthlyFee, requested = before.RequestedPlan }, ct);
        return result;
    }

    public async Task<ServiceResult<PlatformStoreDto>> RequestPlanAsync(int tenantStoreId, string? planId, string actor, CancellationToken ct = default)
    {
        var plan = PlanCatalog.Find(planId);
        if (plan is null || plan.MonthlyFee <= 0) return ServiceResult<PlatformStoreDto>.Invalid("Escolha um plano pago.");
        var p = (await stores.ListAsync(ct)).FirstOrDefault(x => x.StoreId == tenantStoreId);
        if (p is null) return ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound);
        if (string.Equals(p.Plan, plan.Id, StringComparison.OrdinalIgnoreCase))
            return ServiceResult<PlatformStoreDto>.Invalid($"Sua loja já está no plano {plan.Name}.");
        var updated = await billing.SetRequestedPlanAsync(p.Id, plan.Id, Now, ct);
        if (updated is null) return ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound);
        await audit.LogAsync(actor, PlanRequestAction, p.Id, p.StoreId, new { from = p.Plan, to = plan.Id, monthlyFee = plan.MonthlyFee }, ct);
        return ServiceResult<PlatformStoreDto>.Ok(updated);
    }

    public async Task<object> GetStoreNoticeAsync(int tenantStoreId, CancellationToken ct = default, long? ordersThisMonth = null)
    {
        var p = (await stores.ListAsync(ct)).FirstOrDefault(x => x.StoreId == tenantStoreId);
        if (p is null) return new { tracked = false };
        var isProtected = options.Protected.Contains(tenantStoreId);
        // Protegida num plano da tabela (ex.: Fabin no Crescimento) vê plano, uso e cobrança como as demais;
        // só a protegida em plano antigo fica sem eles. Teste grátis nunca vale para protegidas.
        var legacyProtected = isProtected && (PlanCatalog.Find(p.Plan) is null || PlanCatalog.IsTrial(p.Plan));
        var now = Now;

        // Teste Grátis: pedidos desde o início do teste; chegando a 30, encerra já (sem esperar a rotina).
        long? trialOrders = null;
        if (!isProtected && orders is not null && PlanCatalog.TrialActive(p.Plan, p.Courtesy, p.CourtesyUntil, now))
        {
            trialOrders = await orders.CountStoreOrdersInRangeAsync(tenantStoreId, PlanCatalog.TrialStartUtc(p.CourtesyUntil!.Value), now, ct);
            if (PlanCatalog.TrialReachedOrderLimit(trialOrders) && await EndTrialsByOrdersAsync(tenantStoreId, ct) > 0)
            {
                await billing.EvaluateBillingAsync(now, options, ct);
                p = (await stores.ListAsync(ct)).FirstOrDefault(x => x.StoreId == tenantStoreId) ?? p;
            }
        }
        if (ordersThisMonth is null && orders is not null && !legacyProtected && PlanCatalog.Find(p.Plan) is not null)
        {
            var (from, to) = PlanCatalog.CurrentMonthUtc(now);
            ordersThisMonth = await orders.CountStoreOrdersInRangeAsync(tenantStoreId, from, to, ct);
        }
        var plan = PlanCatalog.Find(p.Plan);
        var inTrial = !isProtected && PlanCatalog.TrialActive(p.Plan, p.Courtesy, p.CourtesyUntil, now);
        // Plano que vale no fim do teste: o pedido pelo lojista ou o Essencial (BillingPolicy).
        var requestedPaid = PlanCatalog.Find(p.RequestedPlan) is { MonthlyFee: > 0 } rp ? rp : null;
        var afterTrial = requestedPaid ?? PlanCatalog.Find(PlanCatalog.AfterTrial)!;
        var charged = !p.Courtesy && p.MonthlyFee > 0 && p.NextDueAt is not null;
        return new
        {
            tracked = true,
            monthlyFee = p.MonthlyFee,
            cycleMonths = p.BillingCycleMonths,
            cycleAmount = BillingLedger.PriceFor(p.MonthlyFee, p.BillingCycleMonths, p.DiscountPercent),
            courtesy = p.Courtesy,
            courtesyUntil = p.CourtesyUntil,
            paymentStatus = p.PaymentStatus,
            nextDueAt = p.NextDueAt,
            lastPaymentAt = p.LastPaymentAt,
            active = p.Active,
            billingBlocked = p.BillingBlocked,
            daysOverdue = charged ? BillingPolicy.DaysOverdue(p.NextDueAt, now) : 0,
            daysUntilDue = charged ? Math.Max(0, (p.NextDueAt!.Value.Date - now.Date).Days) : (int?)null,
            blockAt = charged ? BillingPolicy.BlockDate(p.NextDueAt, options.BlockAfterDays) : null,
            blockAfterDays = options.BlockAfterDays,
            // Plano por volume (PlanCatalog). Lojas protegidas (Fabin) e planos antigos: sem limite.
            plan = p.Plan,
            planName = legacyProtected ? null : plan?.Name,
            orderLimit = PlanCatalog.LimitFor(p.Plan, legacyProtected),
            ordersThisMonth,
            // Uso comparado ao limite: no Teste Grátis, pedidos do teste; nos pagos, do mês.
            planOrders = inTrial ? trialOrders : ordersThisMonth,
            trial = inTrial,
            trialEndsAt = inTrial ? p.CourtesyUntil : null,
            trialDaysLeft = inTrial ? Math.Max(0, (int)Math.Ceiling((p.CourtesyUntil!.Value - now).TotalDays)) : (int?)null,
            trialOrderLimit = PlanCatalog.TrialOrderLimit,
            trialDays = PlanCatalog.TrialDays,
            afterTrialPlanName = afterTrial.Name,
            afterTrialMonthlyFee = requestedPaid is null && p.MonthlyFee > 0 ? p.MonthlyFee : afterTrial.MonthlyFee,
            requestedPlan = p.RequestedPlan,
            requestedPlanName = PlanCatalog.Find(p.RequestedPlan)?.Name,
            // Cobrança automática (Asaas): situação, link da fatura em aberto e se falta o CPF/CNPJ.
            autoBillingEnabled = !legacyProtected && autoBilling is { IsActive: true },
            autoBilling = !legacyProtected && autoBilling is { IsActive: true } ? p.AutoBillingStatus : null,
            invoiceUrl = !legacyProtected && autoBilling is { IsActive: true } ? p.NextInvoiceUrl : null,
            hasDocument = Payments.AutoBillingRules.HasValidDocument(p.Cnpj),
            plans = legacyProtected ? null : PlanCatalog.All.Select(x => new
            {
                id = x.Id,
                name = x.Name,
                orderLimit = x.OrderLimit,
                monthlyFee = x.MonthlyFee,
                trialDays = PlanCatalog.IsTrial(x.Id) ? PlanCatalog.TrialDays : (int?)null,
            }),
        };
    }

    /// <summary>Valida, aplica a mudança, reavalia a cobrança e devolve a loja atualizada.</summary>
    private async Task<ServiceResult<PlatformStoreDto>> ChangeAsync(
        string? validationError, Func<Task<PlatformStoreDto?>> change, Guid storeId, CancellationToken ct)
    {
        if (validationError is not null) return ServiceResult<PlatformStoreDto>.Invalid(validationError);
        if (await change() is null) return ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound);
        await EvaluateAllAsync(ct);
        // Cobrança automática: plano/mensalidade/ciclo mudou → cria, atualiza ou cancela a assinatura já.
        if (autoBilling is { IsActive: true }) await autoBilling.ReconcileStoreAsync(storeId, false, ct);
        var current = await stores.GetAsync(storeId, ct);
        return current is null ? ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound) : ServiceResult<PlatformStoreDto>.Ok(current);
    }
}
