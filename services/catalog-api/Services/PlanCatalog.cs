namespace Catalog.Api.Services;

/// <summary>Plano da plataforma. Todos os recursos em todos os planos.</summary>
/// <param name="OrderLimit">
/// Pagos: pedidos por mês-calendário (fuso de São Paulo). Teste Grátis: pedidos durante o teste.
/// null = sem limite.
/// </param>
public sealed record StorePlan(string Id, string Name, int? OrderLimit, decimal MonthlyFee);

/// <summary>Cobrança resultante ao aplicar um plano (troca pela plataforma ou cadastro).</summary>
public sealed record PlanBilling(decimal MonthlyFee, bool Courtesy, DateTime? CourtesyUntil, DateTime? NextDueAt, string PaymentStatus);

/// <summary>
/// Tabela dos planos — a mesma de <c>lib/plans.ts</c> no Next (ids, limites e preços): ao mudar um
/// plano, atualize os dois.
///
/// - Teste Grátis (id <c>starter</c>): 15 dias ou 30 pedidos, o que vier primeiro. É uma cortesia
///   com prazo (<c>CourtesyUntil</c>) e mensalidade já do Essencial: no fim, a rotina de cobrança
///   (<see cref="BillingPolicy"/>) passa a loja para o Essencial com a mensalidade vencendo no dia.
///   Os 30 pedidos encerram o teste antes do prazo (<see cref="TrialReachedOrderLimit"/>).
/// - Planos pagos: o limite mensal só avisa e sugere upgrade; nenhum pedido é recusado por volume.
/// - Planos antigos (teste, basic, premium, trial) não estão aqui: sem limite e com a cobrança que já tinham.
/// </summary>
public static class PlanCatalog
{
    public const string Starter = "starter";
    public const string AfterTrial = "essencial";
    public const int TrialDays = 15;
    public const int TrialOrderLimit = 30;

    public static readonly IReadOnlyList<StorePlan> All =
    [
        new(Starter, "Teste Grátis", TrialOrderLimit, 0m),
        new(AfterTrial, "Essencial", 80, 100m),
        new("crescimento", "Crescimento", 200, 150m),
        new("pro", "Pro Ilimitado", null, 230m),
    ];

    /// <summary>Planos aceitos no cadastro da plataforma (os atuais + os antigos, que continuam válidos).</summary>
    public static readonly IReadOnlySet<string> ValidPlanIds =
        new HashSet<string>(All.Select(p => p.Id).Concat(["basic", "premium", "trial", "teste"]), StringComparer.Ordinal);

    public static StorePlan? Find(string? id)
    {
        var key = (id ?? "").Trim().ToLowerInvariant();
        return All.FirstOrDefault(p => p.Id == key);
    }

    public static bool IsTrial(string? plan) => string.Equals(plan?.Trim(), Starter, StringComparison.OrdinalIgnoreCase);

    /// <summary>Limite do plano; null para planos antigos, Pro e lojas protegidas (Fabin).</summary>
    public static int? LimitFor(string? plan, bool protectedStore = false) =>
        protectedStore ? null : Find(plan)?.OrderLimit;

    /// <summary>
    /// Loja do cadastro gratuito (o antigo "teste" ou o Teste Grátis atual): entra na cota de lojas
    /// de teste e na expiração por abandono (as protegidas, como a Fabin, continuam fora).
    /// </summary>
    public static bool IsFreeSignupPlan(string? plan) => plan == "teste" || plan == Starter;

    /// <summary>Início do teste: o fim (CourtesyUntil) menos os dias do teste.</summary>
    public static DateTime TrialStartUtc(DateTime courtesyUntil) => courtesyUntil.AddDays(-TrialDays);

    /// <summary>Teste ainda correndo (cortesia com prazo no futuro).</summary>
    public static bool TrialActive(string? plan, bool courtesy, DateTime? courtesyUntil, DateTime nowUtc) =>
        IsTrial(plan) && courtesy && courtesyUntil is not null && courtesyUntil > nowUtc;

    /// <summary>Os 30 pedidos do teste encerram o teste antes dos 15 dias.</summary>
    public static bool TrialReachedOrderLimit(long? trialOrders) => trialOrders is not null && trialOrders >= TrialOrderLimit;

    /// <summary>
    /// Cobrança ao aplicar um plano.
    /// - Teste Grátis: (re)começa o teste de 15 dias, sem vencimento; a mensalidade guardada é a do
    ///   Essencial, cobrada quando o teste acabar.
    /// - Plano pago durante um teste em andamento: o teste continua e a mensalidade do plano escolhido
    ///   começa a contar no fim dele.
    /// - Plano pago fora do teste: sai da cortesia e, se ainda não havia vencimento, a primeira
    ///   mensalidade vence no dia da troca (a plataforma registra o pagamento). Quem já tinha
    ///   vencimento mantém a data.
    /// </summary>
    public static PlanBilling BillingFor(
        StorePlan plan, DateTime? currentNextDueAt, string? currentPaymentStatus, DateTime nowUtc,
        bool currentCourtesy = false, DateTime? currentCourtesyUntil = null, string? currentPlan = null)
    {
        if (IsTrial(plan.Id))
            return new PlanBilling(Find(AfterTrial)!.MonthlyFee, true, nowUtc.AddDays(TrialDays), null, "courtesy");
        if (TrialActive(currentPlan, currentCourtesy, currentCourtesyUntil, nowUtc))
            return new PlanBilling(plan.MonthlyFee, true, currentCourtesyUntil, null, "courtesy");
        var nextDue = currentNextDueAt ?? nowUtc.Date;
        var status = nextDue <= nowUtc ? "pending" : (currentPaymentStatus is "paid" or "pending" ? currentPaymentStatus : "pending");
        return new PlanBilling(plan.MonthlyFee, false, null, nextDue, status);
    }

    /// <summary>
    /// Mês-calendário atual no fuso de São Paulo, em UTC [início, fim). É o período do limite dos planos pagos.
    /// </summary>
    public static (DateTime StartUtc, DateTime EndUtc) CurrentMonthUtc(DateTime nowUtc)
    {
        var tz = SaoPaulo();
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), tz);
        var startLocal = new DateTime(local.Year, local.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var endLocal = startLocal.AddMonths(1);
        return (TimeZoneInfo.ConvertTimeToUtc(startLocal, tz), TimeZoneInfo.ConvertTimeToUtc(endLocal, tz));
    }

    /// <summary>
    /// Dias de calendário de São Paulo [from, to], ambos inclusive, em UTC [início, fim). Usado na contagem
    /// de pedidos por período do painel Dev (hoje, ontem, 7/30/60/90 dias ou intervalo de datas).
    /// </summary>
    public static (DateTime StartUtc, DateTime EndUtc) SaoPauloDaysUtc(DateOnly from, DateOnly to)
    {
        var tz = SaoPaulo();
        var startLocal = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var endLocal = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return (TimeZoneInfo.ConvertTimeToUtc(startLocal, tz), TimeZoneInfo.ConvertTimeToUtc(endLocal, tz));
    }

    /// <summary>Data de hoje no fuso de São Paulo.</summary>
    public static DateOnly TodaySaoPaulo(DateTime nowUtc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), SaoPaulo()));

    private static TimeZoneInfo SaoPaulo()
    {
        foreach (var id in new[] { "America/Sao_Paulo", "E. South America Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (TimeZoneNotFoundException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("BRT", TimeSpan.FromHours(-3), "BRT", "BRT");
    }
}
