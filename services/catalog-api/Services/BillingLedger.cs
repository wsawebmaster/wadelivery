using System.Globalization;
using Catalog.Api.Data;
using Catalog.Api.Models;

namespace Catalog.Api.Services;

/// <summary>
/// Cobrança recorrente das lojas: preço do ciclo, dia fixo de vencimento, pagamentos por
/// competência (1 ou vários meses) e estorno. Regras puras sobre a entidade; o repositório persiste.
/// </summary>
public static class BillingLedger
{
    public static readonly int[] Cycles = [1, 3, 6, 12];
    public static readonly string[] Methods = ["pix", "dinheiro", "cartao", "transferencia", "boleto", "outro"];
    public const int MaxMonthsPerPayment = 24;
    public const decimal MaxDiscountPercent = 90;

    /// <summary>Pagamento feito até 15 dias antes do vencimento quita esse vencimento.</summary>
    private const int EarlyPaymentWindowDays = 15;

    public static bool IsValidCycle(int months) => Cycles.Contains(months);

    public static bool IsValidDueDay(int day) => day is >= 1 and <= 28;

    public static string? NormalizeMethod(string? method)
    {
        var m = (method ?? "").Trim().ToLowerInvariant();
        return Methods.Contains(m) ? m : null;
    }

    /// <summary>Valor de N meses com o desconto da loja.</summary>
    public static decimal PriceFor(decimal monthlyFee, int months, decimal discountPercent)
    {
        var discount = Math.Clamp(discountPercent, 0, MaxDiscountPercent);
        return Math.Round(monthlyFee * Math.Max(1, months) * (1 - discount / 100m), 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>Data no mesmo mês com o dia fixo (meio-dia UTC, igual ao painel). Sem dia fixo, mantém.</summary>
    public static DateTime AlignToDueDay(DateTime date, int? dueDay)
    {
        if (dueDay is not int day || !IsValidDueDay(day)) return date;
        return new DateTime(date.Year, date.Month, day, 12, 0, 0, DateTimeKind.Utc);
    }

    public static string MonthKey(DateTime date) => date.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>Id estável para pagamentos antigos (gravados antes de existir o campo).</summary>
    public static string LegacyId(PlatformPaymentDto p) =>
        $"legacy-{p.PaidAt.ToUniversalTime().Ticks:x}-{(long)Math.Round(p.Amount * 100):x}";

    public static List<PlatformPaymentDto> WithIds(IEnumerable<PlatformPaymentDto> payments) =>
        payments.Select(p => string.IsNullOrWhiteSpace(p.Id) ? p with { Id = LegacyId(p), Months = Math.Max(1, p.Months) } : p).ToList();

    /// <summary>
    /// Registra o pagamento: quita a partir do vencimento atual (ou da data do pagamento, se a
    /// loja estava muito atrasada/sem vencimento) e avança o próximo vencimento pelos meses pagos.
    /// </summary>
    public static PlatformPaymentDto ApplyPayment(PlatformStoreEntity store, RegisterPlatformPaymentRequest request, List<PlatformPaymentDto> payments)
    {
        var paidAt = request.PaidAt ?? DateTime.UtcNow;
        var months = Math.Clamp(request.Months ?? store.BillingCycleMonths, 1, MaxMonthsPerPayment);
        var start = store.NextDueAt is { } due && due > paidAt.AddDays(-EarlyPaymentWindowDays) ? due : paidAt;
        var amount = request.Amount ?? PriceFor(store.MonthlyFee, months, store.DiscountPercent);

        var payment = new PlatformPaymentDto(
            paidAt,
            amount,
            string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            Guid.NewGuid().ToString("N"),
            MonthKey(start),
            months,
            NormalizeMethod(request.Method));

        payments.Add(payment);
        Recompute(store, payments);
        store.PaymentStatus = "paid";
        store.Courtesy = false;
        store.NextDueAt = request.NextDueAt ?? AlignToDueDay(start.AddMonths(months), store.DueDay);
        return payment;
    }

    /// <summary>Estorna um pagamento: volta o vencimento pelos meses que ele quitava. Null = não encontrado/já estornado.</summary>
    public static PlatformPaymentDto? Reverse(PlatformStoreEntity store, List<PlatformPaymentDto> payments, string paymentId, string? reason, DateTime nowUtc)
    {
        var index = payments.FindIndex(p => p.Id == paymentId);
        if (index < 0 || payments[index].ReversedAt is not null) return null;

        var reversed = payments[index] with
        {
            ReversedAt = nowUtc,
            ReversalReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()
        };
        payments[index] = reversed;
        if (store.NextDueAt is { } due)
            store.NextDueAt = AlignToDueDay(due.AddMonths(-Math.Max(1, reversed.Months)), store.DueDay);
        Recompute(store, payments);
        // A rotina de cobrança recalcula atraso/bloqueio a partir do novo vencimento.
        if (store.PaymentStatus is "paid") store.PaymentStatus = "pending";
        return reversed;
    }

    /// <summary>Ordena o histórico e atualiza o último pagamento (ignora estornados).</summary>
    public static void Recompute(PlatformStoreEntity store, List<PlatformPaymentDto> payments)
    {
        payments.Sort((a, b) => b.PaidAt.CompareTo(a.PaidAt));
        store.LastPaymentAt = payments.FirstOrDefault(p => p.ReversedAt is null)?.PaidAt;
    }

    /// <summary>Aplica o reajuste agendado quando chega a data. True = mudou.</summary>
    public static bool ApplyPendingFee(PlatformStoreEntity store, DateTime nowUtc)
    {
        if (store.PendingMonthlyFee is not decimal fee || store.PendingFeeFrom is not DateTime from || from > nowUtc)
            return false;
        store.MonthlyFee = fee;
        store.PendingMonthlyFee = null;
        store.PendingFeeFrom = null;
        return true;
    }
}
