using Catalog.Api.Data;
using Catalog.Api.Services;

namespace Catalog.Api.Tests;

/// <summary>Planos: tabela, Teste Grátis (15 dias ou 30 pedidos), cobrança ao trocar e mês em São Paulo.</summary>
public class PlanCatalogTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
    private static readonly BillingOptions Options = new(BlockAfterDays: 5, TrialDays: 30, DefaultMonthlyFee: 150m, ManualUnblockGraceDays: 3);

    [Fact]
    public void Plans_match_the_official_table()
    {
        Assert.Equal(["starter", "essencial", "crescimento", "pro"], PlanCatalog.All.Select(p => p.Id));
        Assert.Equal(["Teste Grátis", "Essencial", "Crescimento", "Pro Ilimitado"], PlanCatalog.All.Select(p => p.Name));
        Assert.Equal([30, 80, 200, (int?)null], PlanCatalog.All.Select(p => p.OrderLimit));
        Assert.Equal([0m, 100m, 150m, 230m], PlanCatalog.All.Select(p => p.MonthlyFee));
        Assert.Equal(15, PlanCatalog.TrialDays);
        Assert.Equal(30, PlanCatalog.TrialOrderLimit);
        Assert.All(PlanCatalog.All, p => Assert.Equal(0m, p.MonthlyFee % 0.5m));
    }

    [Theory]
    [InlineData("starter", false, 30)]
    [InlineData(" Crescimento ", false, 200)]
    [InlineData("pro", false, null)]
    [InlineData("teste", false, null)]
    [InlineData("basic", false, null)]
    [InlineData(null, false, null)]
    [InlineData("starter", true, null)]
    public void Limit_is_null_for_old_plans_pro_and_protected_stores(string? plan, bool isProtected, int? expected) =>
        Assert.Equal(expected, PlanCatalog.LimitFor(plan, isProtected));

    [Fact]
    public void Old_plans_remain_valid_for_the_platform_form()
    {
        foreach (var id in new[] { "starter", "essencial", "crescimento", "pro", "basic", "premium", "trial", "teste" })
            Assert.Contains(id, PlanCatalog.ValidPlanIds);
        Assert.DoesNotContain("gold", PlanCatalog.ValidPlanIds);
    }

    [Theory]
    [InlineData("teste", true)]
    [InlineData("starter", true)]
    [InlineData("essencial", false)]
    [InlineData(null, false)]
    public void Free_signup_plan_covers_old_and_new_trial(string? plan, bool expected) =>
        Assert.Equal(expected, PlanCatalog.IsFreeSignupPlan(plan));

    [Fact]
    public void Trial_lasts_15_days_without_due_date_and_keeps_essencial_fee_for_later()
    {
        var b = PlanCatalog.BillingFor(PlanCatalog.Find("starter")!, Now.AddDays(-3), "overdue", Now);
        Assert.Equal(new PlanBilling(100m, true, Now.AddDays(15), null, "courtesy"), b);
        Assert.Equal(Now, PlanCatalog.TrialStartUtc(b.CourtesyUntil!.Value));
    }

    [Fact]
    public void Paid_plan_during_trial_keeps_trial_and_starts_charging_at_its_end()
    {
        var end = Now.AddDays(6);
        var b = PlanCatalog.BillingFor(PlanCatalog.Find("crescimento")!, null, "courtesy", Now, true, end, "starter");
        Assert.Equal(new PlanBilling(150m, true, end, null, "courtesy"), b);
    }

    [Fact]
    public void Paid_plan_outside_trial_is_due_today_or_keeps_existing_date()
    {
        var plan = PlanCatalog.Find("crescimento")!;
        Assert.Equal(new PlanBilling(150m, false, null, Now.Date, "pending"), PlanCatalog.BillingFor(plan, null, "paid", Now));

        var future = Now.AddDays(10);
        Assert.Equal(new PlanBilling(150m, false, null, future, "paid"), PlanCatalog.BillingFor(plan, future, "paid", Now));
        // Cortesia de plano antigo (não é o Teste Grátis) não segura o plano pago.
        Assert.False(PlanCatalog.BillingFor(plan, null, "courtesy", Now, true, Now.AddDays(5), "teste").Courtesy);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(29L, false)]
    [InlineData(30L, true)]
    [InlineData(45L, true)]
    public void Thirty_orders_end_the_trial(long? orders, bool expected) =>
        Assert.Equal(expected, PlanCatalog.TrialReachedOrderLimit(orders));

    [Fact]
    public void Trial_active_only_for_trial_plan_with_future_deadline()
    {
        Assert.True(PlanCatalog.TrialActive("starter", true, Now.AddDays(1), Now));
        Assert.False(PlanCatalog.TrialActive("starter", true, Now.AddMinutes(-1), Now));
        Assert.False(PlanCatalog.TrialActive("starter", false, Now.AddDays(1), Now));
        Assert.False(PlanCatalog.TrialActive("teste", true, Now.AddDays(1), Now));
    }

    private static PlatformStoreEntity TrialStore(DateTime until, decimal fee = 100m, string plan = "starter") => new()
    {
        Id = Guid.NewGuid(),
        Name = "Loja",
        Plan = plan,
        MonthlyFee = fee,
        Courtesy = true,
        CourtesyUntil = until,
        PaymentStatus = "courtesy",
        PaymentsJson = "[]",
        Active = true,
        Status = "active",
    };

    [Fact]
    public void Trial_end_moves_store_to_essencial_with_pending_fee_due_on_trial_end()
    {
        var end = Now.AddHours(-2);
        var s = TrialStore(end);

        Assert.True(BillingPolicy.Apply(s, Now, Options));

        Assert.Equal("essencial", s.Plan);
        Assert.Equal(100m, s.MonthlyFee);
        Assert.False(s.Courtesy);
        Assert.Equal(end, s.NextDueAt);
        Assert.Equal("pending", s.PaymentStatus);
        Assert.True(s.Active);
    }

    [Fact]
    public void Trial_end_without_stored_fee_still_charges_essencial()
    {
        var s = TrialStore(Now.AddHours(-1), fee: 0m);
        BillingPolicy.Apply(s, Now, Options);
        Assert.Equal(("essencial", 100m), (s.Plan, s.MonthlyFee));
    }

    [Fact]
    public void Requested_paid_plan_takes_effect_when_trial_ends()
    {
        var s = TrialStore(Now.AddHours(-1));
        s.RequestedPlan = "crescimento";
        s.RequestedPlanAt = Now.AddDays(-5);

        BillingPolicy.Apply(s, Now, Options);

        Assert.Equal(("crescimento", 150m, "pending"), (s.Plan, s.MonthlyFee, s.PaymentStatus));
        Assert.Null(s.RequestedPlan);
        Assert.Null(s.RequestedPlanAt);
    }

    [Fact]
    public void Chosen_paid_plan_is_kept_when_trial_ends()
    {
        var s = TrialStore(Now.AddHours(-1), fee: 150m, plan: "crescimento");
        BillingPolicy.Apply(s, Now, Options);
        Assert.Equal(("crescimento", 150m, "pending"), (s.Plan, s.MonthlyFee, s.PaymentStatus));
    }

    [Fact]
    public void Trial_in_progress_is_untouched()
    {
        var s = TrialStore(Now.AddDays(3));
        Assert.False(BillingPolicy.Apply(s, Now, Options));
        Assert.Equal(("starter", true), (s.Plan, s.Courtesy));
    }

    [Fact]
    public void Month_range_uses_sao_paulo_calendar()
    {
        // 01/12 02:00 UTC ainda é 30/11 23:00 em São Paulo: conta no mês de novembro.
        var (start, end) = PlanCatalog.CurrentMonthUtc(new DateTime(2026, 12, 1, 2, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 11, 1, 3, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc), end);

        var (decStart, _) = PlanCatalog.CurrentMonthUtc(new DateTime(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc), decStart);
    }
}
