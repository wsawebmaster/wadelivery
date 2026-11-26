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
    /// <summary>Situação da mensalidade para o aviso no painel do lojista (tenant).</summary>
    Task<object> GetStoreNoticeAsync(int tenantStoreId, CancellationToken ct = default);
}

public sealed class PlatformBillingService(
    IPlatformStoreReader stores,
    IPlatformBillingRepository billing,
    BillingOptions options,
    TimeProvider clock,
    IPlatformAuditLog audit) : IPlatformBillingService
{
    public const string ReminderAction = "reminder.whatsapp";

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public Task<ServiceResult<PlatformStoreDto>> RegisterPaymentAsync(Guid storeId, RegisterPlatformPaymentRequest request, CancellationToken ct = default) =>
        ChangeAsync(BillingRequestValidator.Validate(request), () => billing.RegisterPaymentAsync(storeId, request, ct), storeId, ct);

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
            return await ChangeAsync(BillingRequestValidator.Validate(request),
                () => billing.ReversePaymentAsync(storeId, paymentId, request.Reason, ct), storeId, ct);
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

    public Task<int> EvaluateAllAsync(CancellationToken ct = default) => billing.EvaluateBillingAsync(Now, options, ct);

    public async Task<object> GetStoreNoticeAsync(int tenantStoreId, CancellationToken ct = default)
    {
        var p = (await stores.ListAsync(ct)).FirstOrDefault(x => x.StoreId == tenantStoreId);
        if (p is null) return new { tracked = false };
        var now = Now;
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
        };
    }

    /// <summary>Valida, aplica a mudança, reavalia a cobrança e devolve a loja atualizada.</summary>
    private async Task<ServiceResult<PlatformStoreDto>> ChangeAsync(
        string? validationError, Func<Task<PlatformStoreDto?>> change, Guid storeId, CancellationToken ct)
    {
        if (validationError is not null) return ServiceResult<PlatformStoreDto>.Invalid(validationError);
        if (await change() is null) return ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound);
        await EvaluateAllAsync(ct);
        var current = await stores.GetAsync(storeId, ct);
        return current is null ? ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound) : ServiceResult<PlatformStoreDto>.Ok(current);
    }
}
