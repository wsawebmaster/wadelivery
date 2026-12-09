using Catalog.Api.Data;
using Catalog.Api.Models;
using Catalog.Api.Services;
using Xunit;

namespace Catalog.Api.Tests;

public class ReferralRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    private static PlatformPaymentDto Pay(decimal amount, string id = "p1", DateTime? reversed = null) =>
        new(Now.AddDays(-1), amount, null, id, "2026-12", 1, "pix", reversed);

    private static PlatformStoreEntity PaidStore(int storeId = 10) => new()
    {
        StoreId = storeId, Active = true, Plan = "essencial", MonthlyFee = 100, Courtesy = false, PaymentStatus = "paid"
    };

    [Fact]
    public void QualifiedOnlyWithRealPayment()
    {
        Assert.False(ReferralRules.IsQualified([]));
        Assert.False(ReferralRules.IsQualified([Pay(0)]));
        Assert.False(ReferralRules.IsQualified([Pay(100, reversed: Now)]));
        Assert.True(ReferralRules.IsQualified([Pay(0, "a"), Pay(100, "b")]));
    }

    [Fact]
    public void LinkOnlyForStoreThatPaidAtLeastOnce()
    {
        Assert.False(ReferralRules.CanShareLink([]));
        Assert.False(ReferralRules.CanShareLink([Pay(0)]));
        Assert.False(ReferralRules.CanShareLink([Pay(100, reversed: Now)]));
        Assert.True(ReferralRules.CanShareLink([Pay(100)]));
    }

    [Fact]
    public void RewardCountsUntilItsPaymentIsReversed()
    {
        Assert.False(ReferralRules.IsRewarded(null, null, []));
        Assert.True(ReferralRules.IsRewarded(Now, "r1", [Pay(0, "r1")]));
        Assert.False(ReferralRules.IsRewarded(Now, "r1", [Pay(0, "r1", reversed: Now)]));
    }

    [Fact]
    public void StatusFollowsTheReferredStore()
    {
        var trial = new PlatformStoreEntity { Active = true, Courtesy = true, CourtesyUntil = Now.AddDays(5), Plan = "starter" };
        var due = new PlatformStoreEntity { Active = true, Courtesy = false, Plan = "essencial" };
        var gone = new PlatformStoreEntity { Active = false, Plan = "starter" };
        Assert.Equal(ReferralRules.InTrial, ReferralRules.Status(trial, false, false, Now));
        Assert.Equal(ReferralRules.AwaitingPayment, ReferralRules.Status(due, false, false, Now));
        Assert.Equal(ReferralRules.Lost, ReferralRules.Status(gone, false, false, Now));
        Assert.Equal(ReferralRules.CreditPending, ReferralRules.Status(due, true, false, Now));
        Assert.Equal(ReferralRules.CreditApplied, ReferralRules.Status(due, true, true, Now));
    }

    [Fact]
    public void RewardOnlyForActivePaidReferrer()
    {
        Assert.Null(ReferralRules.CanReward(PaidStore(), Now));
        // Loja protegida (Fabin, StoreId 1) num plano pago participa como as demais.
        Assert.Null(ReferralRules.CanReward(PaidStore(storeId: 1), Now));
        var inactive = PaidStore(); inactive.Active = false;
        Assert.NotNull(ReferralRules.CanReward(inactive, Now));
        var trial = PaidStore(); trial.Plan = "starter"; trial.Courtesy = true; trial.CourtesyUntil = Now.AddDays(3);
        Assert.NotNull(ReferralRules.CanReward(trial, Now));
        var courtesy = PaidStore(); courtesy.Courtesy = true;
        Assert.NotNull(ReferralRules.CanReward(courtesy, Now));
    }

    [Fact]
    public void RewardPaymentAdvancesDueDateByOneMonthWithoutCharging()
    {
        var store = PaidStore();
        store.NextDueAt = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
        var payments = new List<PlatformPaymentDto>();
        var reward = BillingLedger.ApplyPayment(store, new RegisterPlatformPaymentRequest { Amount = 0, Months = 1, Method = ReferralRules.RewardMethod, PaidAt = Now }, payments);
        Assert.Equal(0, reward.Amount);
        Assert.Equal(new DateTime(2027, 1, 20, 0, 0, 0, DateTimeKind.Utc), store.NextDueAt);
        // O lançamento de recompensa não qualifica ninguém (R$ 0).
        Assert.False(ReferralRules.IsQualified(payments));
    }

    [Fact]
    public void PaymentsJsonIsReadLikeTheRepository()
    {
        var list = ReferralRules.Payments("""[{"paidAt":"2026-12-01T00:00:00Z","amount":100,"id":"x","months":1}]""");
        Assert.Single(list);
        Assert.Equal(100, list[0].Amount);
        Assert.Empty(ReferralRules.Payments("not json"));
        Assert.Empty(ReferralRules.Payments(null));
    }
}
