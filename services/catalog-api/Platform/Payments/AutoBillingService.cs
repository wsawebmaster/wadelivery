using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Catalog.Api.Data;
using Catalog.Api.Models;
using Catalog.Api.Repositories;
using Catalog.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Catalog.Api.Platform.Payments;

/// <summary>Cobrança automática das mensalidades (assinaturas no Asaas). Só com PostgreSQL e Payments ligado.</summary>
public interface IAutoBillingService
{
    bool IsActive { get; }
    /// <summary>Rotina (BillingWorker): cria/atualiza/cancela assinaturas e concilia as cobranças (1x/dia por loja).</summary>
    Task<int> ReconcileAllAsync(CancellationToken ct);
    /// <summary>Uma loja, já (Dev "Sincronizar", mudança de plano/cobrança, documento informado). Nunca lança.</summary>
    Task<ServiceResult<PlatformStoreDto>> ReconcileStoreAsync(Guid platformStoreId, bool checkPayments, CancellationToken ct);
    Task<ServiceResult<PlatformStoreDto>> EnableAsync(Guid platformStoreId, CancellationToken ct);
    Task<ServiceResult<PlatformStoreDto>> DisableAsync(Guid platformStoreId, CancellationToken ct);
    /// <summary>Lojista informa CPF/CNPJ para emitir a fatura (o Asaas exige).</summary>
    Task<ServiceResult<bool>> SetDocumentAsync(int tenantStoreId, string? document, CancellationToken ct);
    /// <summary>Webhook do Asaas: grava o evento (idempotente) e aplica a cobrança. Nunca lança.</summary>
    Task<string> HandleWebhookAsync(JsonElement body, CancellationToken ct);
    /// <summary>
    /// Pagamento registrado à mão pelo Dev numa loja com assinatura: marca as cobranças em aberto do Asaas como
    /// "recebidas em dinheiro" (uma por mês pago) e liga os ids ao lançamento, para a fatura parar de cobrar e o
    /// pagamento não entrar duas vezes. Falha no Asaas fica em AutoBillingError. Nunca lança.
    /// </summary>
    Task MirrorManualPaymentAsync(Guid platformStoreId, string paymentId, CancellationToken ct);
    /// <summary>Estorno de um pagamento manual espelhado: desfaz o "recebido em dinheiro" no Asaas. Nunca lança.</summary>
    Task UndoManualMirrorAsync(Guid platformStoreId, string paymentId, CancellationToken ct);
    /// <summary>Só no sandbox: paga a cobrança em aberto mais antiga ("recebido em dinheiro") e concilia na hora.</summary>
    Task<ServiceResult<PlatformStoreDto>> SimulatePaymentAsync(Guid platformStoreId, CancellationToken ct);
    /// <summary>Painel do lojista ("Assinatura e pagamentos"): faturas do Asaas, histórico e documento (mascarado).</summary>
    Task<object> GetStoreSubscriptionAsync(int tenantStoreId, CancellationToken ct);
    /// <summary>Token do webhook confere (comparação em tempo constante)? Sem token configurado: recusa.</summary>
    bool WebhookTokenMatches(string? token);
}

public sealed class AutoBillingService(
    IServiceProvider services,
    PaymentsOptions options,
    BillingOptions billingOptions,
    IPaymentGateway gateway,
    IPlatformAuditLog audit,
    IMemoryCache cache,
    TimeProvider clock,
    ILogger<AutoBillingService> logger) : IAutoBillingService
{
    public const string StartAction = "billing.auto-start";
    public const string UpdateAction = "billing.auto-update";
    public const string CancelAction = "billing.auto-cancel";
    public const string FailAction = "billing.auto-failed";
    public const string PaidAction = "payment.auto";
    public const string ReversedAction = "payment.auto-reverse";
    public const string MirrorAction = "payment.mirror";
    public const string MirrorUndoAction = "payment.mirror-undo";
    public const string SimulateAction = "payment.simulate";

    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(20);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public bool IsActive => options.IsActive;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private CatalogDbContext? Db => services.GetService<CatalogDbContext>();

    public async Task<int> ReconcileAllAsync(CancellationToken ct)
    {
        if (!IsActive || Db is not { } db) return 0;
        var now = Now;
        var candidates = await db.PlatformStores
            .Where(p => p.StoreId != null && p.StoreId > 0 && (p.GatewaySubscriptionId != null || (!p.Courtesy && p.MonthlyFee > 0)))
            .ToListAsync(ct);
        var changed = 0;
        foreach (var store in candidates)
        {
            var due = store.AutoBillingCheckedAt is null || now - store.AutoBillingCheckedAt >= CheckEvery;
            if (await ReconcileAsync(db, store, due, ct)) changed++;
        }
        if (changed > 0) cache.Remove(CatalogCacheKeys.PlatformStores);
        return changed;
    }

    public async Task<ServiceResult<PlatformStoreDto>> ReconcileStoreAsync(Guid platformStoreId, bool checkPayments, CancellationToken ct)
    {
        if (Db is not { } db) return ServiceResult<PlatformStoreDto>.Invalid("A cobrança automática requer PostgreSQL.");
        var store = await db.PlatformStores.FirstOrDefaultAsync(p => p.Id == platformStoreId, ct);
        if (store is null) return ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound);
        if (IsActive)
        {
            await ReconcileAsync(db, store, checkPayments, ct);
            cache.Remove(CatalogCacheKeys.PlatformStores);
        }
        return await CurrentAsync(platformStoreId, ct);
    }

    public async Task<ServiceResult<PlatformStoreDto>> EnableAsync(Guid platformStoreId, CancellationToken ct)
    {
        if (!IsActive) return ServiceResult<PlatformStoreDto>.Invalid("A cobrança automática está desligada (Payments:Enabled e chave do Asaas).");
        if (Db is not { } db) return ServiceResult<PlatformStoreDto>.Invalid("A cobrança automática requer PostgreSQL.");
        var store = await db.PlatformStores.FirstOrDefaultAsync(p => p.Id == platformStoreId, ct);
        if (store is null) return ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound);
        if (store.StoreId is int sid && billingOptions.Protected.Contains(sid))
            return ServiceResult<PlatformStoreDto>.Invalid("Loja protegida: a cobrança automática não se aplica.");
        if (store.AutoBillingStatus is null or AutoBillingRules.StatusCanceled or AutoBillingRules.StatusDisabled)
        {
            store.AutoBillingStatus = AutoBillingRules.StatusRequested;
            store.AutoBillingError = null;
            await db.SaveChangesAsync(ct);
        }
        return await ReconcileStoreAsync(platformStoreId, true, ct);
    }

    public async Task<ServiceResult<PlatformStoreDto>> DisableAsync(Guid platformStoreId, CancellationToken ct)
    {
        if (Db is not { } db) return ServiceResult<PlatformStoreDto>.Invalid("A cobrança automática requer PostgreSQL.");
        var store = await db.PlatformStores.FirstOrDefaultAsync(p => p.Id == platformStoreId, ct);
        if (store is null) return ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound);
        store.AutoBillingStatus = AutoBillingRules.StatusDisabled;
        await db.SaveChangesAsync(ct);
        // Com a assinatura ativa, a reconciliação cancela no Asaas (Decide → Cancel).
        return await ReconcileStoreAsync(platformStoreId, false, ct);
    }

    public async Task<ServiceResult<bool>> SetDocumentAsync(int tenantStoreId, string? document, CancellationToken ct)
    {
        if (!AutoBillingRules.HasValidDocument(document))
            return ServiceResult<bool>.Invalid("Informe um CPF ou CNPJ válido.");
        if (Db is not { } db) return ServiceResult<bool>.Invalid("A cobrança automática requer PostgreSQL.");
        var store = await db.PlatformStores.FirstOrDefaultAsync(p => p.StoreId == tenantStoreId, ct);
        if (store is null) return ServiceResult<bool>.NotFound(ServiceResultHttp.StoreNotFound);
        var digits = CatalogInputValidation.DigitsOnly(document);
        store.Cnpj = digits.Length == 14 ? CatalogInputValidation.NormalizeCnpj(digits) ?? digits : digits;
        store.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync("lojista", "billing.document", store.Id, store.StoreId, new { type = digits.Length == 14 ? "CNPJ" : "CPF" }, ct);
        await ReconcileStoreAsync(store.Id, false, ct);
        return ServiceResult<bool>.NoContent();
    }

    public bool WebhookTokenMatches(string? token)
    {
        if (string.IsNullOrEmpty(options.WebhookToken) || string.IsNullOrEmpty(token)) return false;
        return CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(token)), SHA256.HashData(Encoding.UTF8.GetBytes(options.WebhookToken)));
    }

    public async Task<string> HandleWebhookAsync(JsonElement body, CancellationToken ct)
    {
        if (Db is not { } db) return "no-database";
        var eventId = body.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : null;
        var eventType = body.TryGetProperty("event", out var evEl) && evEl.ValueKind == JsonValueKind.String ? evEl.GetString() ?? "" : "";
        var payment = body.TryGetProperty("payment", out var payEl) ? AsaasGateway.ParsePayment(payEl) : null;
        if (string.IsNullOrEmpty(eventId)) eventId = $"{eventType}:{payment?.Id}:{payment?.Status}";
        if (eventId.Length > 80) eventId = eventId[..80];

        // Idempotência: o Asaas entrega "ao menos uma vez". Evento já gravado = nada a fazer.
        if (await db.PaymentEvents.AnyAsync(e => e.Provider == AutoBillingRules.Source && e.EventId == eventId, ct))
            return "duplicate";
        var record = new PaymentEventEntity
        {
            Provider = AutoBillingRules.Source,
            EventId = eventId,
            EventType = eventType.Length > 60 ? eventType[..60] : eventType,
            PaymentId = payment?.Id is { Length: <= 60 } pid ? pid : null,
            ReceivedAt = Now,
        };
        db.PaymentEvents.Add(record);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return "duplicate"; }

        try
        {
            if (payment is null || !eventType.StartsWith("PAYMENT_", StringComparison.Ordinal))
                return await FinishAsync(db, record, "ignored", null, ct);
            var store = await FindStoreAsync(db, payment, ct);
            if (store is null) return await FinishAsync(db, record, "unknown-store", null, ct);
            record.PlatformStoreId = store.Id;
            if (store.StoreId is int sid && billingOptions.Protected.Contains(sid))
                return await FinishAsync(db, record, "ignored", null, ct);
            if (eventType == "PAYMENT_RECEIVED_IN_CASH_UNDONE") payment = payment with { Status = AutoBillingRules.UndoneStatus };
            var outcome = await ApplyPaymentAsync(db, store, payment, ct);
            if (outcome != GatewayPaymentOutcome.None) cache.Remove(CatalogCacheKeys.PlatformStores);
            return await FinishAsync(db, record, OutcomeName(outcome), null, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Webhook do Asaas {EventId} não aplicado; a conciliação diária tenta de novo.", eventId);
            return await FinishAsync(db, record, "error", ex.Message, ct);
        }
    }

    public async Task MirrorManualPaymentAsync(Guid platformStoreId, string paymentId, CancellationToken ct)
    {
        if (!IsActive || Db is not { } db) return;
        var store = await db.PlatformStores.FirstOrDefaultAsync(p => p.Id == platformStoreId, ct);
        if (store is null || string.IsNullOrEmpty(store.GatewaySubscriptionId)) return;
        if (store.StoreId is int sid && billingOptions.Protected.Contains(sid)) return;
        var payments = Deserialize(store.PaymentsJson);
        var index = payments.FindIndex(p => p.Id == paymentId);
        if (index < 0 || payments[index].Source == AutoBillingRules.Source) return;
        var manual = payments[index];
        var settled = new List<string>();
        try
        {
            var charges = await gateway.ListSubscriptionPaymentsAsync(store.GatewaySubscriptionId, ct);
            var paidOn = DateOnly.FromDateTime(manual.PaidAt);
            foreach (var charge in AutoBillingRules.OpenChargesToSettle(charges, manual.Months))
            {
                await gateway.ReceiveInCashAsync(charge.Id, paidOn, charge.Value, ct);
                settled.Add(charge.Id);
            }
            store.AutoBillingError = null;
        }
        catch (Exception ex) when (ex is PaymentGatewayException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            var message = $"Pagamento registrado, mas a fatura continua em aberto no Asaas: {(ex is PaymentGatewayException ? ex.Message : "Asaas indisponível no momento.")}";
            store.AutoBillingError = message.Length > 300 ? message[..300] : message;
            await audit.LogAsync(PlatformAuditService.SystemActor, FailAction, store.Id, store.StoreId, new { action = "mirror", error = store.AutoBillingError }, ct);
        }
        if (settled.Count > 0)
        {
            // Os ids ficam no lançamento manual: a conciliação/webhook vê "já lançado" e não soma de novo.
            payments[index] = manual with { ExternalId = string.Join(',', AutoBillingRules.ExternalIds(manual).Concat(settled).Distinct()) };
            store.PaymentsJson = JsonSerializer.Serialize(payments, JsonOptions);
            await audit.LogAsync(PlatformAuditService.SystemActor, MirrorAction, store.Id, store.StoreId, new { charges = settled.Count, paymentIds = settled }, ct);
            await RefreshInvoicesAsync(db, store, ct);
        }
        store.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        cache.Remove(CatalogCacheKeys.PlatformStores);
    }

    public async Task UndoManualMirrorAsync(Guid platformStoreId, string paymentId, CancellationToken ct)
    {
        if (!IsActive || Db is not { } db) return;
        var store = await db.PlatformStores.FirstOrDefaultAsync(p => p.Id == platformStoreId, ct);
        if (store is null) return;
        var manual = Deserialize(store.PaymentsJson).FirstOrDefault(p => p.Id == paymentId);
        if (manual is null || manual.Source == AutoBillingRules.Source) return;
        var ids = AutoBillingRules.ExternalIds(manual);
        if (ids.Count == 0) return;
        try
        {
            foreach (var id in ids) await gateway.UndoReceivedInCashAsync(id, ct);
            store.AutoBillingError = null;
            await audit.LogAsync(PlatformAuditService.SystemActor, MirrorUndoAction, store.Id, store.StoreId, new { charges = ids.Count, paymentIds = ids }, ct);
            await RefreshInvoicesAsync(db, store, ct);
        }
        catch (Exception ex) when (ex is PaymentGatewayException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            var message = $"Pagamento estornado aqui, mas a fatura continua quitada no Asaas: {(ex is PaymentGatewayException ? ex.Message : "Asaas indisponível no momento.")}";
            store.AutoBillingError = message.Length > 300 ? message[..300] : message;
            await audit.LogAsync(PlatformAuditService.SystemActor, FailAction, store.Id, store.StoreId, new { action = "mirror-undo", error = store.AutoBillingError }, ct);
        }
        store.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        cache.Remove(CatalogCacheKeys.PlatformStores);
    }

    public async Task<ServiceResult<PlatformStoreDto>> SimulatePaymentAsync(Guid platformStoreId, CancellationToken ct)
    {
        if (!IsActive) return ServiceResult<PlatformStoreDto>.Invalid("A cobrança automática está desligada.");
        if (!options.IsSandbox) return ServiceResult<PlatformStoreDto>.Invalid("Simular pagamento só existe no sandbox do Asaas.");
        if (Db is not { } db) return ServiceResult<PlatformStoreDto>.Invalid("A cobrança automática requer PostgreSQL.");
        var store = await db.PlatformStores.FirstOrDefaultAsync(p => p.Id == platformStoreId, ct);
        if (store is null) return ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound);
        if (string.IsNullOrEmpty(store.GatewaySubscriptionId))
            return ServiceResult<PlatformStoreDto>.Invalid("A loja ainda não tem assinatura no Asaas.");
        try
        {
            var charges = await gateway.ListSubscriptionPaymentsAsync(store.GatewaySubscriptionId, ct);
            if (AutoBillingRules.OpenChargesToSettle(charges, 1).FirstOrDefault() is not { } charge)
                return ServiceResult<PlatformStoreDto>.Invalid("Não há fatura em aberto no Asaas para simular.");
            await gateway.ReceiveInCashAsync(charge.Id, AutoBillingRules.FirstDueDate(null, Now), charge.Value, ct);
            await audit.LogAsync("dev", SimulateAction, store.Id, store.StoreId, new { paymentId = charge.Id, value = charge.Value }, ct);
            // Concilia já: o pagamento entra como do Asaas (mesmo caminho do webhook).
            await RefreshInvoicesAsync(db, store, ct);
            store.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            cache.Remove(CatalogCacheKeys.PlatformStores);
        }
        catch (Exception ex) when (ex is PaymentGatewayException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return ServiceResult<PlatformStoreDto>.Invalid(ex is PaymentGatewayException ? ex.Message : "Asaas indisponível no momento.");
        }
        return await CurrentAsync(platformStoreId, ct);
    }

    /// <summary>Relê as cobranças (aplica pagas/estornadas, atualiza o link em aberto) e limpa o cache do lojista.</summary>
    private async Task RefreshInvoicesAsync(CatalogDbContext db, PlatformStoreEntity store, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(store.GatewaySubscriptionId)) return;
        cache.Remove($"asaas-invoices:{store.GatewaySubscriptionId}");
        await CheckPaymentsAsync(db, store, ct);
    }

    public async Task<object> GetStoreSubscriptionAsync(int tenantStoreId, CancellationToken ct)
    {
        if (Db is not { } db) return new { tracked = false };
        var store = await db.PlatformStores.AsNoTracking().FirstOrDefaultAsync(p => p.StoreId == tenantStoreId, ct);
        if (store is null || billingOptions.Protected.Contains(tenantStoreId)) return new { tracked = false };

        // Faturas direto do Asaas (cache curto: a tela pode ser recarregada várias vezes).
        IReadOnlyList<GatewayPayment> invoices = [];
        string? invoicesError = null;
        if (IsActive && !string.IsNullOrEmpty(store.GatewaySubscriptionId))
        {
            var key = $"asaas-invoices:{store.GatewaySubscriptionId}";
            if (!cache.TryGetValue(key, out IReadOnlyList<GatewayPayment>? cached) || cached is null)
            {
                try
                {
                    cached = await gateway.ListSubscriptionPaymentsAsync(store.GatewaySubscriptionId, ct);
                    cache.Set(key, cached, TimeSpan.FromSeconds(60));
                }
                catch (Exception ex) when (ex is PaymentGatewayException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
                {
                    logger.LogWarning("Faturas da loja {Store} indisponíveis: {Error}", store.Id, ex.Message);
                    invoicesError = "Não foi possível consultar as faturas agora. Tente de novo em instantes.";
                }
            }
            invoices = cached ?? [];
        }

        var payments = Deserialize(store.PaymentsJson);
        var digits = CatalogInputValidation.DigitsOnly(store.Cnpj);
        return new
        {
            tracked = true,
            autoBillingEnabled = IsActive,
            autoBilling = IsActive ? store.AutoBillingStatus : null,
            invoiceUrl = IsActive ? store.NextInvoiceUrl : null,
            hasDocument = AutoBillingRules.HasValidDocument(store.Cnpj),
            documentType = digits.Length == 14 ? "CNPJ" : digits.Length == 11 ? "CPF" : null,
            document = MaskDocument(digits),
            invoicesError,
            invoices = invoices
                .OrderBy(p => p.Status is "PENDING" or "OVERDUE" ? 0 : 1)
                .ThenByDescending(p => p.DueDate)
                .Take(12)
                .Select(p => new
                {
                    id = p.Id,
                    dueDate = p.DueDate,
                    value = p.Value,
                    status = p.Status,
                    method = p.BillingType is null or "UNDEFINED" ? null : AutoBillingRules.MethodFor(p.BillingType),
                    paymentDate = p.PaymentDate,
                    invoiceUrl = AutoBillingRules.SafeInvoiceUrl(p.InvoiceUrl),
                    receiptUrl = AutoBillingRules.SafeInvoiceUrl(p.ReceiptUrl),
                }),
            // Histórico (manual e Asaas), sem as observações internas da plataforma.
            payments = payments
                .OrderByDescending(p => p.PaidAt)
                .Take(24)
                .Select(p => new
                {
                    id = p.Id,
                    paidAt = p.PaidAt,
                    amount = p.Amount,
                    referenceMonth = p.ReferenceMonth,
                    months = p.Months,
                    method = p.Method,
                    source = p.Source == AutoBillingRules.Source ? "asaas" : "manual",
                    reversedAt = p.ReversedAt,
                }),
        };
    }

    /// <summary>CPF •••.982.247-•• / CNPJ 12.345.678/••••-95 (o lojista confere sem expor o número inteiro).</summary>
    public static string? MaskDocument(string digits) => digits.Length switch
    {
        11 => $"•••.{digits[3..6]}.{digits[6..9]}-••",
        14 => $"{digits[..2]}.{digits[2..5]}.{digits[5..8]}/••••-{digits[12..]}",
        _ => null,
    };

    // ── internos ──

    private async Task<bool> ReconcileAsync(CatalogDbContext db, PlatformStoreEntity store, bool checkPayments, CancellationToken ct)
    {
        var changed = false;
        var action = AutoBillingRules.Decide(store, billingOptions.Protected);
        try
        {
            switch (action)
            {
                case AutoBillingAction.NeedDocument:
                    if (store.AutoBillingStatus != AutoBillingRules.StatusPendingDocument)
                    {
                        store.AutoBillingStatus = AutoBillingRules.StatusPendingDocument;
                        store.AutoBillingError = null;
                        changed = true;
                    }
                    break;
                case AutoBillingAction.Create:
                    await CreateAsync(store, ct);
                    changed = true;
                    await audit.LogAsync(PlatformAuditService.SystemActor, StartAction, store.Id, store.StoreId,
                        new { value = store.AutoBillingValue, cycle = store.AutoBillingCycle, store.NextDueAt }, ct);
                    break;
                case AutoBillingAction.Update:
                    var value = AutoBillingRules.ValueFor(store);
                    await gateway.UpdateSubscriptionAsync(store.GatewaySubscriptionId!, value, AutoBillingRules.CycleFor(store.BillingCycleMonths), ct);
                    store.AutoBillingValue = value;
                    store.AutoBillingCycle = store.BillingCycleMonths;
                    store.AutoBillingStatus = AutoBillingRules.StatusActive;
                    store.AutoBillingError = null;
                    changed = true;
                    await audit.LogAsync(PlatformAuditService.SystemActor, UpdateAction, store.Id, store.StoreId,
                        new { value, cycle = store.BillingCycleMonths }, ct);
                    break;
                case AutoBillingAction.Cancel:
                    // Antes de cancelar, concilia: um pagamento recente não pode se perder.
                    await CheckPaymentsAsync(db, store, ct);
                    await gateway.CancelSubscriptionAsync(store.GatewaySubscriptionId!, ct);
                    store.GatewaySubscriptionId = null;
                    // O cliente é procurado de novo pela referência ao recriar (FindCustomerAsync): assim a troca
                    // de sandbox para produção não reaproveita um id que não existe na outra conta.
                    store.GatewayCustomerId = null;
                    store.AutoBillingValue = null;
                    store.AutoBillingCycle = null;
                    store.NextInvoiceUrl = null;
                    if (store.AutoBillingStatus != AutoBillingRules.StatusDisabled) store.AutoBillingStatus = AutoBillingRules.StatusCanceled;
                    store.AutoBillingError = null;
                    changed = true;
                    await audit.LogAsync(PlatformAuditService.SystemActor, CancelAction, store.Id, store.StoreId, new { store.Plan }, ct);
                    break;
            }
            // Logo após criar, busca a primeira cobrança: o link "Pagar agora" já aparece para o lojista.
            if ((checkPayments || action == AutoBillingAction.Create)
                && !string.IsNullOrEmpty(store.GatewaySubscriptionId) && action != AutoBillingAction.Cancel)
            {
                await CheckPaymentsAsync(db, store, ct);
                changed = true;
            }
        }
        catch (Exception ex) when (ex is PaymentGatewayException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            var message = ex is PaymentGatewayException ? ex.Message : "Asaas indisponível no momento.";
            if (store.AutoBillingError != message)
                await audit.LogAsync(PlatformAuditService.SystemActor, FailAction, store.Id, store.StoreId, new { action = action.ToString(), error = message }, ct);
            store.AutoBillingStatus = AutoBillingRules.StatusFailed;
            store.AutoBillingError = message.Length > 300 ? message[..300] : message;
            changed = true;
            logger.LogWarning("Cobrança automática da loja {Store}: {Error}", store.Id, message);
        }
        if (changed)
        {
            store.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        return changed;
    }

    private async Task CreateAsync(PlatformStoreEntity store, CancellationToken ct)
    {
        var reference = store.Id.ToString();
        var customerId = store.GatewayCustomerId
            ?? await gateway.FindCustomerAsync(reference, ct)
            ?? await gateway.CreateCustomerAsync(new GatewayCustomer(
                (string.IsNullOrWhiteSpace(store.RazaoSocial) ? store.Name : store.RazaoSocial!).Trim(),
                CatalogInputValidation.DigitsOnly(store.Cnpj),
                string.IsNullOrWhiteSpace(store.Email) ? null : store.Email.Trim(),
                MobilePhone(store.Phone),
                reference), ct);
        store.GatewayCustomerId = customerId;
        var value = AutoBillingRules.ValueFor(store);
        var plan = PlanCatalog.Find(store.Plan)?.Name ?? "Mensalidade";
        var subscriptionId = await gateway.CreateSubscriptionAsync(new GatewaySubscriptionRequest(
            customerId, value, AutoBillingRules.FirstDueDate(store.NextDueAt, Now),
            AutoBillingRules.CycleFor(store.BillingCycleMonths),
            $"WaDelivery — plano {plan} ({store.Name})", reference), ct);
        store.GatewaySubscriptionId = subscriptionId;
        store.AutoBillingValue = value;
        store.AutoBillingCycle = store.BillingCycleMonths;
        store.AutoBillingStatus = AutoBillingRules.StatusActive;
        store.AutoBillingError = null;
    }

    /// <summary>Conciliação: aplica as cobranças da assinatura (pagas, estornadas, fatura em aberto).</summary>
    private async Task CheckPaymentsAsync(CatalogDbContext db, PlatformStoreEntity store, CancellationToken ct)
    {
        var list = await gateway.ListSubscriptionPaymentsAsync(store.GatewaySubscriptionId!, ct);
        foreach (var p in list.OrderBy(x => x.DueDate ?? DateOnly.MaxValue))
            await ApplyPaymentAsync(db, store, p, ct, save: false);
        // Sem cobrança em aberto: o link antigo não vale mais.
        if (!list.Any(p => p.Status is "PENDING" or "OVERDUE" && AutoBillingRules.SafeInvoiceUrl(p.InvoiceUrl) == store.NextInvoiceUrl))
            store.NextInvoiceUrl = list.Where(p => p.Status is "PENDING" or "OVERDUE").OrderBy(p => p.DueDate)
                .Select(p => AutoBillingRules.SafeInvoiceUrl(p.InvoiceUrl)).FirstOrDefault(u => u is not null);
        store.AutoBillingCheckedAt = Now;
    }

    private async Task<GatewayPaymentOutcome> ApplyPaymentAsync(
        CatalogDbContext db, PlatformStoreEntity store, GatewayPayment payment, CancellationToken ct, bool save = true)
    {
        var payments = Deserialize(store.PaymentsJson);
        var outcome = AutoBillingRules.Apply(store, payments, payment, Now);
        if (outcome is GatewayPaymentOutcome.None or GatewayPaymentOutcome.Duplicate) return outcome;
        // A tela "Assinatura e pagamentos" do lojista volta a consultar as faturas.
        if (!string.IsNullOrEmpty(store.GatewaySubscriptionId)) cache.Remove($"asaas-invoices:{store.GatewaySubscriptionId}");
        store.PaymentsJson = JsonSerializer.Serialize(payments, JsonOptions);
        store.UpdatedAt = DateTime.UtcNow;
        if (save) await db.SaveChangesAsync(ct);
        if (outcome == GatewayPaymentOutcome.Paid)
            await audit.LogAsync(PlatformAuditService.SystemActor, PaidAction, store.Id, store.StoreId,
                new { amount = payment.Value, method = payments.FirstOrDefault(x => x.ExternalId == payment.Id)?.Method ?? AutoBillingRules.MethodFor(payment.BillingType), paymentId = payment.Id }, ct);
        else if (outcome == GatewayPaymentOutcome.Reversed)
            await audit.LogAsync(PlatformAuditService.SystemActor, ReversedAction, store.Id, store.StoreId,
                new { status = payment.Status, paymentId = payment.Id }, ct);
        return outcome;
    }

    private static async Task<PlatformStoreEntity?> FindStoreAsync(CatalogDbContext db, GatewayPayment p, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(p.Subscription)
            && await db.PlatformStores.FirstOrDefaultAsync(s => s.GatewaySubscriptionId == p.Subscription, ct) is { } bySub)
            return bySub;
        if (Guid.TryParse(p.ExternalReference, out var id)
            && await db.PlatformStores.FirstOrDefaultAsync(s => s.Id == id, ct) is { } byRef)
            return byRef;
        if (!string.IsNullOrEmpty(p.Customer))
            return await db.PlatformStores.FirstOrDefaultAsync(s => s.GatewayCustomerId == p.Customer, ct);
        return null;
    }

    private async Task<string> FinishAsync(CatalogDbContext db, PaymentEventEntity record, string outcome, string? error, CancellationToken ct)
    {
        record.Outcome = outcome;
        record.Error = error is { Length: > 300 } e ? e[..300] : error;
        try { await db.SaveChangesAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Não foi possível gravar o resultado do webhook."); }
        return outcome;
    }

    private async Task<ServiceResult<PlatformStoreDto>> CurrentAsync(Guid id, CancellationToken ct)
    {
        var reader = services.GetService<IPlatformStoreReader>();
        var current = reader is null ? null : await reader.GetAsync(id, ct);
        return current is null ? ServiceResult<PlatformStoreDto>.NotFound(ServiceResultHttp.StoreNotFound) : ServiceResult<PlatformStoreDto>.Ok(current);
    }

    private static string OutcomeName(GatewayPaymentOutcome o) => o switch
    {
        GatewayPaymentOutcome.Paid => "paid",
        GatewayPaymentOutcome.Duplicate => "duplicate",
        GatewayPaymentOutcome.Reversed => "reversed",
        GatewayPaymentOutcome.InvoiceUpdated => "invoice",
        _ => "ignored",
    };

    /// <summary>Celular no formato do Asaas (DDD + número, sem o 55).</summary>
    public static string? MobilePhone(string? phone)
    {
        var digits = CatalogInputValidation.DigitsOnly(phone);
        if (digits.Length is 12 or 13 && digits.StartsWith("55", StringComparison.Ordinal)) digits = digits[2..];
        return digits.Length is 10 or 11 ? digits : null;
    }

    private static List<PlatformPaymentDto> Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return BillingLedger.WithIds(JsonSerializer.Deserialize<List<PlatformPaymentDto>>(json, JsonOptions) ?? []); }
        catch (JsonException) { return []; }
    }
}

/// <summary>Sem Payments ligado: nada é chamado fora (o painel segue no registro manual).</summary>
public sealed class DisabledPaymentGateway : IPaymentGateway
{
    private static PaymentGatewayException Off() => new("Cobrança automática desligada.");
    public Task<string?> FindCustomerAsync(string externalReference, CancellationToken ct) => throw Off();
    public Task<string> CreateCustomerAsync(GatewayCustomer customer, CancellationToken ct) => throw Off();
    public Task<string> CreateSubscriptionAsync(GatewaySubscriptionRequest request, CancellationToken ct) => throw Off();
    public Task UpdateSubscriptionAsync(string subscriptionId, decimal value, string cycle, CancellationToken ct) => throw Off();
    public Task CancelSubscriptionAsync(string subscriptionId, CancellationToken ct) => throw Off();
    public Task<IReadOnlyList<GatewayPayment>> ListSubscriptionPaymentsAsync(string subscriptionId, CancellationToken ct) => throw Off();
    public Task ReceiveInCashAsync(string paymentId, DateOnly paymentDate, decimal value, CancellationToken ct) => throw Off();
    public Task UndoReceivedInCashAsync(string paymentId, CancellationToken ct) => throw Off();
}
