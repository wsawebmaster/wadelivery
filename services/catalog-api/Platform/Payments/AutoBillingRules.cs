using Catalog.Api.Data;
using Catalog.Api.Models;
using Catalog.Api.Services;

namespace Catalog.Api.Platform.Payments;

public enum AutoBillingAction { None, NeedDocument, Create, Update, Cancel }

public enum GatewayPaymentOutcome { None, Paid, Duplicate, Reversed, InvoiceUpdated }

/// <summary>
/// Regras puras da cobrança automática: quando a loja deve ter assinatura no Asaas, por quanto e em que
/// ciclo, e como uma cobrança do Asaas vira (ou desfaz) um pagamento no histórico (BillingLedger).
/// </summary>
public static class AutoBillingRules
{
    public const string StatusRequested = "requested";
    public const string StatusPendingDocument = "pending_document";
    public const string StatusActive = "active";
    public const string StatusFailed = "failed";
    public const string StatusCanceled = "canceled";
    /// <summary>Desligada pelo Dev nesta loja: a rotina não recria a assinatura.</summary>
    public const string StatusDisabled = "disabled";
    public const string Source = "asaas";

    private static readonly string[] PaidStatuses = ["RECEIVED", "CONFIRMED", "RECEIVED_IN_CASH"];
    /// <summary>RECEIVED_IN_CASH_UNDONE: marcado pelo webhook PAYMENT_RECEIVED_IN_CASH_UNDONE ("recebido em dinheiro" desfeito no Asaas).</summary>
    private static readonly string[] ReversalStatuses = ["REFUNDED", "CHARGEBACK_REQUESTED", UndoneStatus];
    public const string UndoneStatus = "RECEIVED_IN_CASH_UNDONE";
    private static readonly string[] OpenStatuses = ["PENDING", "OVERDUE"];

    public static string CycleFor(int months) => months switch
    {
        3 => "QUARTERLY",
        6 => "SEMIANNUALLY",
        12 => "YEARLY",
        _ => "MONTHLY",
    };

    public static int MonthsFor(string? cycle) => cycle switch
    {
        "QUARTERLY" => 3,
        "SEMIANNUALLY" => 6,
        "YEARLY" => 12,
        _ => 1,
    };

    /// <summary>
    /// A loja deve ter assinatura? Fora: protegidas (Fabin), sem StoreId, excluídas, desligadas pelo Dev,
    /// em teste/cortesia ou sem mensalidade. Dentro: planos pagos do PlanCatalog e lojas antigas em que o
    /// Dev ligou a cobrança automática (status diferente de nulo/cancelado).
    /// </summary>
    public static bool IsEligible(PlatformStoreEntity s, IReadOnlySet<int> protectedIds)
    {
        if (s.StoreId is not int id || id <= 0) return false;
        // Loja protegida (Fabin): só com a cobrança ligada pelo Dev; nunca por conta própria.
        if (protectedIds.Contains(id) && s.AutoBillingStatus is null or StatusCanceled or StatusDisabled) return false;
        if (s.DeletedAt is not null || s.AutoBillingStatus == StatusDisabled) return false;
        if (s.Courtesy || s.MonthlyFee <= 0) return false;
        var paidCatalogPlan = PlanCatalog.Find(s.Plan) is { MonthlyFee: > 0 };
        return paidCatalogPlan || (s.AutoBillingStatus is not null && s.AutoBillingStatus != StatusCanceled);
    }

    /// <summary>CPF (11 dígitos) ou CNPJ, inclusive o alfanumérico (12 letras/números + 2 dígitos verificadores).</summary>
    public static bool HasValidDocument(string? document) => NormalizeDocument(document) is not null;

    /// <summary>
    /// Documento sem máscara, como vai para o Asaas: CPF só com dígitos; CNPJ com letras maiúsculas e números
    /// (o CNPJ alfanumérico mantém as letras). Null quando não é um CPF/CNPJ válido.
    /// </summary>
    public static string? NormalizeDocument(string? document)
    {
        var cnpj = CatalogInputValidation.NormalizeCnpj(document);
        if (cnpj is { Length: 14 } && CatalogInputValidation.IsValidCnpj(cnpj)) return cnpj;
        var cpf = CatalogInputValidation.DigitsOnly(document);
        return cpf.Length == 11 && cnpj is { Length: 11 } && CatalogInputValidation.IsValidCpf(cpf) ? cpf : null;
    }

    /// <summary>Valor do ciclo com desconto (o mesmo do registro manual).</summary>
    public static decimal ValueFor(PlatformStoreEntity s) =>
        BillingLedger.PriceFor(s.MonthlyFee, s.BillingCycleMonths, s.DiscountPercent);

    public static AutoBillingAction Decide(PlatformStoreEntity s, IReadOnlySet<int> protectedIds)
    {
        var hasSubscription = !string.IsNullOrEmpty(s.GatewaySubscriptionId);
        if (!IsEligible(s, protectedIds)) return hasSubscription ? AutoBillingAction.Cancel : AutoBillingAction.None;
        if (!hasSubscription) return HasValidDocument(s.Cnpj) ? AutoBillingAction.Create : AutoBillingAction.NeedDocument;
        return s.AutoBillingValue != ValueFor(s) || s.AutoBillingCycle != s.BillingCycleMonths
            ? AutoBillingAction.Update
            : AutoBillingAction.None;
    }

    /// <summary>Primeiro vencimento da assinatura: o vencimento da loja, nunca no passado (data de São Paulo).</summary>
    public static DateOnly FirstDueDate(DateTime? nextDueAt, DateTime nowUtc)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, SaoPaulo));
        if (nextDueAt is not DateTime due) return today;
        var d = DateOnly.FromDateTime(due);
        return d < today ? today : d;
    }

    /// <summary>Só links de fatura do próprio Asaas (https) vão para o painel do lojista.</summary>
    public static string? SafeInvoiceUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host == "asaas.com" || u.Host.EndsWith(".asaas.com", StringComparison.OrdinalIgnoreCase))
            ? u.ToString()
            : null;

    public static string MethodFor(string? billingType) => billingType switch
    {
        "PIX" => "pix",
        "BOLETO" => "boleto",
        "CREDIT_CARD" or "DEBIT_CARD" => "cartao",
        "TRANSFER" or "DEPOSIT" => "transferencia",
        _ => "outro",
    };

    /// <summary>
    /// Aplica uma cobrança do Asaas à loja: paga → lança o pagamento (uma vez por cobrança, pelo ExternalId) e
    /// desfaz o bloqueio por atraso; estornada/contestada → estorna o lançamento; em aberto → guarda o link.
    /// </summary>
    public static GatewayPaymentOutcome Apply(PlatformStoreEntity store, List<PlatformPaymentDto> payments, GatewayPayment p, DateTime nowUtc)
    {
        if (PaidStatuses.Contains(p.Status))
        {
            // Já lançada: pelo Asaas (mesmo id) ou por um pagamento manual espelhado nesta cobrança.
            if (payments.Any(x => ExternalIds(x).Contains(p.Id))) return GatewayPaymentOutcome.Duplicate;
            var paidAt = p.PaymentDate is DateOnly d ? d.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc) : nowUtc;
            if (paidAt > nowUtc) paidAt = nowUtc;
            var applied = BillingLedger.ApplyPayment(store, new RegisterPlatformPaymentRequest
            {
                PaidAt = paidAt,
                Amount = p.Value,
                Months = Math.Max(1, store.AutoBillingCycle ?? store.BillingCycleMonths),
                Method = p.Status == "RECEIVED_IN_CASH" ? "dinheiro" : MethodFor(p.BillingType),
                Note = "Asaas",
            }, payments);
            var index = payments.FindIndex(x => x.Id == applied.Id);
            payments[index] = applied with { ExternalId = p.Id, Source = Source };
            if (store.BillingBlocked) BillingPolicy.Unblock(store);
            store.BillingBlockSuspendedUntil = null;
            if (store.NextInvoiceUrl is not null && store.NextInvoiceUrl == SafeInvoiceUrl(p.InvoiceUrl)) store.NextInvoiceUrl = null;
            return GatewayPaymentOutcome.Paid;
        }
        if (ReversalStatuses.Contains(p.Status))
        {
            var paid = payments.FirstOrDefault(x => ExternalIds(x).Contains(p.Id) && x.ReversedAt is null);
            if (paid?.Id is null) return GatewayPaymentOutcome.None;
            var reason = p.Status switch
            {
                "REFUNDED" => "Estornado no Asaas",
                UndoneStatus => "Recebimento desfeito no Asaas",
                _ => "Contestação (chargeback) no Asaas",
            };
            return BillingLedger.Reverse(store, payments, paid.Id, reason, nowUtc) is null
                ? GatewayPaymentOutcome.None
                : GatewayPaymentOutcome.Reversed;
        }
        if (OpenStatuses.Contains(p.Status) && SafeInvoiceUrl(p.InvoiceUrl) is { } url && store.NextInvoiceUrl != url)
        {
            store.NextInvoiceUrl = url;
            return GatewayPaymentOutcome.InvoiceUpdated;
        }
        return GatewayPaymentOutcome.None;
    }

    /// <summary>Ids de cobrança do Asaas ligados ao lançamento (um, ou vários quando o pagamento manual quitou vários meses).</summary>
    public static IReadOnlyList<string> ExternalIds(PlatformPaymentDto p) =>
        string.IsNullOrWhiteSpace(p.ExternalId)
            ? []
            : p.ExternalId.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Cobranças em aberto a quitar por um pagamento manual: as mais antigas primeiro, uma por mês pago.</summary>
    public static IReadOnlyList<GatewayPayment> OpenChargesToSettle(IEnumerable<GatewayPayment> charges, int months) =>
        charges
            .Where(c => OpenStatuses.Contains(c.Status))
            .OrderBy(c => c.DueDate ?? DateOnly.MaxValue)
            .Take(Math.Max(1, months))
            .ToList();

    private static readonly TimeZoneInfo SaoPaulo = FindSaoPaulo();

    private static TimeZoneInfo FindSaoPaulo()
    {
        foreach (var id in new[] { "America/Sao_Paulo", "E. South America Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("BRT", TimeSpan.FromHours(-3), "BRT", "BRT");
    }
}
