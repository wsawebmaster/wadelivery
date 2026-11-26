using Catalog.Api.Models;
using Catalog.Api.Services;

namespace Catalog.Api.Platform.Billing;

/// <summary>Validação das entradas de cobrança (só formato e limites; regras ficam no BillingLedger/BillingPolicy).</summary>
public static class BillingRequestValidator
{
    public const decimal MaxMonthlyFee = 100_000;
    public const decimal MaxPaymentAmount = 1_000_000;
    public const int MaxNoteLength = 200;
    public const int MaxPlanNotesLength = 500;
    public const int MaxReminderNoteLength = 300;

    public static string? Validate(RegisterPlatformPaymentRequest body)
    {
        if (body.Amount is < 0 or > MaxPaymentAmount) return "Valor do pagamento inválido.";
        if (!MoneyRules.IsAllowed(body.Amount)) return MoneyRules.Message("Valor do pagamento");
        if (body.Months is < 1 or > BillingLedger.MaxMonthsPerPayment)
            return $"Informe de 1 a {BillingLedger.MaxMonthsPerPayment} meses.";
        if (!string.IsNullOrWhiteSpace(body.Method) && BillingLedger.NormalizeMethod(body.Method) is null)
            return "Forma de pagamento inválida.";
        if (body.Note is { Length: > MaxNoteLength }) return $"Observação muito longa (máx. {MaxNoteLength} caracteres).";
        return null;
    }

    /// <param name="storedMonthlyFee">Mensalidade já gravada: continua aceita mesmo fora dos múltiplos de 0,50.</param>
    public static string? Validate(UpdatePlatformBillingRequest body, decimal? storedMonthlyFee = null)
    {
        if (body.MonthlyFee is < 0 or > MaxMonthlyFee) return "Mensalidade inválida.";
        if (!MoneyRules.IsAllowed(body.MonthlyFee, storedMonthlyFee)) return MoneyRules.Message("Mensalidade");
        if (body.ClearPendingFee != true && !MoneyRules.IsAllowed(body.PendingMonthlyFee)) return MoneyRules.Message("Nova mensalidade do reajuste");
        if (body.PaymentNotes is { Length: > MaxPlanNotesLength }) return $"Observação muito longa (máx. {MaxPlanNotesLength} caracteres).";
        if (body.BillingCycleMonths is int cycle && !BillingLedger.IsValidCycle(cycle)) return "Ciclo inválido (1, 3, 6 ou 12 meses).";
        if (body.DueDay is int dueDay && !BillingLedger.IsValidDueDay(dueDay)) return "Dia de vencimento inválido (1 a 28).";
        if (body.DiscountPercent is < 0 or > BillingLedger.MaxDiscountPercent) return "Desconto inválido (0 a 90%).";
        var schedulingFee = body.ClearPendingFee != true && (body.PendingMonthlyFee is not null || body.PendingFeeFrom is not null);
        if (schedulingFee && (body.PendingMonthlyFee is not (>= 0 and <= MaxMonthlyFee) || body.PendingFeeFrom is null))
            return "Informe o novo valor e a data do reajuste.";
        return null;
    }

    public static string? Validate(ReversePlatformPaymentRequest body) =>
        body.Reason is { Length: > MaxNoteLength } ? $"Motivo muito longo (máx. {MaxNoteLength} caracteres)." : null;
}
