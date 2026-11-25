using Catalog.Api.Data;
using Catalog.Api.Models;
using Catalog.Api.Services;

namespace Catalog.Api.Tests;

public class BillingLedgerTests
{
    private static readonly DateTime Due = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly BillingOptions Options = new(BlockAfterDays: 5, TrialDays: 30, DefaultMonthlyFee: 100m, ManualUnblockGraceDays: 3);

    private static PlatformStoreEntity Store(decimal fee = 100m, int cycle = 1, decimal discount = 0, int? dueDay = null, DateTime? due = null) => new()
    {
        Id = Guid.NewGuid(),
        Name = "Loja",
        MonthlyFee = fee,
        BillingCycleMonths = cycle,
        DiscountPercent = discount,
        DueDay = dueDay,
        NextDueAt = due ?? Due,
        PaymentStatus = "pending",
        Active = true,
        Status = "active",
    };

    [Theory]
    [InlineData(100, 1, 0, 100)]
    [InlineData(100, 12, 10, 1080)]
    [InlineData(99.9, 3, 5, 284.72)]
    public void PriceFor_applies_months_and_discount(decimal fee, int months, decimal discount, decimal expected) =>
        Assert.Equal(expected, BillingLedger.PriceFor(fee, months, discount));

    [Fact]
    public void Payment_defaults_to_cycle_price_and_advances_due_by_cycle()
    {
        var store = Store(cycle: 3, discount: 10);
        var payments = new List<PlatformPaymentDto>();

        var p = BillingLedger.ApplyPayment(store, new RegisterPlatformPaymentRequest { PaidAt = Due.AddDays(-2), Method = "PIX" }, payments);

        Assert.Equal(270m, p.Amount);
        Assert.Equal(3, p.Months);
        Assert.Equal("2026-11", p.ReferenceMonth);
        Assert.Equal("pix", p.Method);
        Assert.Equal(new DateTime(2027, 2, 10, 12, 0, 0, DateTimeKind.Utc), store.NextDueAt);
        Assert.Equal("paid", store.PaymentStatus);
        Assert.Equal(Due.AddDays(-2), store.LastPaymentAt);
    }

    [Fact]
    public void Payment_of_several_months_with_fixed_due_day()
    {
        var store = Store(dueDay: 5, due: new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc));
        var payments = new List<PlatformPaymentDto>();

        BillingLedger.ApplyPayment(store, new RegisterPlatformPaymentRequest { PaidAt = Due, Months = 6 }, payments);

        Assert.Equal(new DateTime(2027, 5, 5, 12, 0, 0, DateTimeKind.Utc), store.NextDueAt);
        Assert.Equal(600m, payments[0].Amount);
    }

    [Fact]
    public void Long_overdue_payment_starts_from_payment_date()
    {
        var store = Store(due: Due.AddMonths(-3));
        var payments = new List<PlatformPaymentDto>();

        var p = BillingLedger.ApplyPayment(store, new RegisterPlatformPaymentRequest { PaidAt = Due }, payments);

        Assert.Equal("2026-11", p.ReferenceMonth);
        Assert.Equal(Due.AddMonths(1), store.NextDueAt);
    }

    [Fact]
    public void Reverse_moves_due_back_and_keeps_entry_in_history()
    {
        var store = Store();
        var payments = new List<PlatformPaymentDto>();
        var first = BillingLedger.ApplyPayment(store, new RegisterPlatformPaymentRequest { PaidAt = Due.AddDays(-30) }, payments);
        var wrong = BillingLedger.ApplyPayment(store, new RegisterPlatformPaymentRequest { PaidAt = Due.AddDays(-1), Months = 3 }, payments);
        Assert.Equal(Due.AddMonths(4), store.NextDueAt);

        var reversed = BillingLedger.Reverse(store, payments, wrong.Id!, "Lançado em dobro", Due);

        Assert.NotNull(reversed);
        Assert.Equal("Lançado em dobro", reversed!.ReversalReason);
        Assert.Equal(Due.AddMonths(1), store.NextDueAt);
        Assert.Equal(first.PaidAt, store.LastPaymentAt);
        Assert.Equal(2, payments.Count);
        Assert.Null(BillingLedger.Reverse(store, payments, wrong.Id!, null, Due)); // já estornado
        Assert.Null(BillingLedger.Reverse(store, payments, "nao-existe", null, Due));
    }

    [Fact]
    public void Reversing_the_only_payment_makes_store_overdue_again()
    {
        var store = Store();
        var payments = new List<PlatformPaymentDto>();
        var p = BillingLedger.ApplyPayment(store, new RegisterPlatformPaymentRequest { PaidAt = Due }, payments);

        BillingLedger.Reverse(store, payments, p.Id!, null, Due.AddDays(3));
        BillingPolicy.Apply(store, Due.AddDays(3), Options);

        Assert.Null(store.LastPaymentAt);
        Assert.Equal(Due, store.NextDueAt);
        Assert.Equal("overdue", store.PaymentStatus);
    }

    [Fact]
    public void Legacy_payments_get_stable_ids()
    {
        var legacy = new PlatformPaymentDto(Due, 150m, "Pix");
        var a = BillingLedger.WithIds([legacy]);
        var b = BillingLedger.WithIds([legacy]);
        Assert.Equal(a[0].Id, b[0].Id);
        Assert.StartsWith("legacy-", a[0].Id);
        Assert.Equal(1, a[0].Months);
    }

    [Fact]
    public void Scheduled_fee_adjustment_applies_on_date()
    {
        var store = Store(due: Due.AddDays(20));
        store.PendingMonthlyFee = 129.9m;
        store.PendingFeeFrom = Due;

        Assert.False(BillingPolicy.Apply(store, Due.AddDays(-1), Options));
        Assert.Equal(100m, store.MonthlyFee);

        Assert.True(BillingPolicy.Apply(store, Due, Options));
        Assert.Equal(129.9m, store.MonthlyFee);
        Assert.Null(store.PendingMonthlyFee);
        Assert.Null(store.PendingFeeFrom);
    }

    [Theory]
    [InlineData(31, false)]
    [InlineData(0, false)]
    [InlineData(28, true)]
    public void Due_day_is_limited_to_28(int day, bool valid) => Assert.Equal(valid, BillingLedger.IsValidDueDay(day));

    [Fact]
    public void Align_to_due_day_keeps_month()
    {
        var aligned = BillingLedger.AlignToDueDay(new DateTime(2027, 2, 27, 3, 0, 0, DateTimeKind.Utc), 15);
        Assert.Equal(new DateTime(2027, 2, 15, 12, 0, 0, DateTimeKind.Utc), aligned);
    }
}
