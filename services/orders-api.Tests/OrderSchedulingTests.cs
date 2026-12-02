using Orders.Api;

namespace Orders.Api.Tests;

/// <summary>Encomendas: prazo dos produtos, horário de corte, antecedência e horário da loja (São Paulo, UTC-3).</summary>
public class OrderSchedulingTests
{
    // Seg–sáb 10:00–20:00, domingo fechado; quarta com pausa 14:00–15:00.
    private static readonly StoreSchedulingInfo Store = new(
        Enumerable.Range(0, 7).Select(d => new ScheduleDayInfo(d, d != 0, "10:00", "20:00",
            BreakEnabled: d == 3, BreakStart: d == 3 ? "14:00" : "", BreakEnd: d == 3 ? "15:00" : "")).ToList(),
        "18:00",
        30,
        Accepting: true);

    private static readonly LeadTimeInfo TwoDays = new(2, "days");

    /// <summary>Terça, 01/12/2026, no horário de São Paulo.</summary>
    private static DateTime TuesdayAt(int hour) => new(2026, 12, 1, hour + 3, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void BeforeCutoff_TwoDays_StartsOnThursday()
    {
        var (ok, error) = OrderScheduling.Resolve("2026-12-03T11:00", [TwoDays], Store, TuesdayAt(10));
        Assert.Null(error);
        Assert.Equal(new DateTime(2026, 12, 3, 14, 0, 0, DateTimeKind.Utc), ok);

        var (_, early) = OrderScheduling.Resolve("2026-12-02T15:00", [TwoDays], Store, TuesdayAt(10));
        Assert.Contains("qui, 03/12", early);
    }

    [Fact]
    public void AfterCutoff_TwoDays_StartsOnFriday()
    {
        var (_, error) = OrderScheduling.Resolve("2026-12-03T11:00", [TwoDays], Store, TuesdayAt(19));
        Assert.Contains("sex, 04/12", error);
        Assert.Null(OrderScheduling.Resolve("2026-12-04T11:00", [TwoDays], Store, TuesdayAt(19)).Error);
    }

    [Fact]
    public void WithoutCutoff_TodayCountsUntilMidnight()
    {
        var noCutoff = Store with { Cutoff = "" };
        Assert.Null(OrderScheduling.Resolve("2026-12-03T11:00", [TwoDays], noCutoff, TuesdayAt(19)).Error);
    }

    [Fact]
    public void Hours_CountFromNow()
    {
        var sixHours = new LeadTimeInfo(6, "hours");
        Assert.Null(OrderScheduling.Resolve("2026-12-01T16:00", [sixHours], Store, TuesdayAt(10)).Error);
        Assert.NotNull(OrderScheduling.Resolve("2026-12-01T15:30", [sixHours], Store, TuesdayAt(10)).Error);
    }

    [Theory]
    [InlineData("2026-12-06T11:00")] // domingo: fechado
    [InlineData("2026-12-03T09:30")] // antes de abrir
    [InlineData("2026-12-03T20:00")] // já fechou
    [InlineData("2026-12-09T14:30")] // quarta, na pausa
    public void RejectsTimesWhenStoreIsClosed(string chosen)
    {
        var (_, error) = OrderScheduling.Resolve(chosen, [TwoDays], Store, TuesdayAt(10));
        Assert.Contains("não funciona", error);
    }

    [Fact]
    public void RejectsBeyondMaxAdvance()
    {
        Assert.Null(OrderScheduling.Resolve("2026-12-31T11:00", [TwoDays], Store, TuesdayAt(10)).Error);
        var (_, error) = OrderScheduling.Resolve("2027-01-02T11:00", [TwoDays], Store, TuesdayAt(10));
        Assert.Contains("30 dias", error);
    }

    [Fact]
    public void CrossesYearEnd()
    {
        var now = new DateTime(2026, 12, 30, 13, 0, 0, DateTimeKind.Utc); // qua, 30/12 10:00
        Assert.Null(OrderScheduling.Resolve("2027-01-02T11:00", [new LeadTimeInfo(3, "days")], Store, now).Error); // sáb
    }

    [Fact]
    public void MixedCart_UsesLongestLeadTime()
    {
        var earliest = OrderScheduling.EarliestLocal([new LeadTimeInfo(1, "days"), new LeadTimeInfo(40, "hours")], "18:00",
            new DateTime(2026, 12, 1, 10, 0, 0));
        Assert.Equal(new DateTime(2026, 12, 3, 2, 0, 0), earliest);
    }

    [Fact]
    public void PausedStore_RejectsLeadTimeItems_ButNotRegularOrders()
    {
        var paused = Store with { Accepting = false };
        var (_, error) = OrderScheduling.Resolve("2026-12-03T11:00", [TwoDays], paused, TuesdayAt(10));
        Assert.Contains("não está aceitando encomendas", error);
        Assert.Equal((null, null), OrderScheduling.Resolve(null, [], paused, TuesdayAt(10)));
    }

    [Fact]
    public void WithoutLeadTime_IgnoresRequestedDate()
    {
        Assert.Equal((null, null), OrderScheduling.Resolve("qualquer coisa", [], Store, TuesdayAt(10)));
    }

    [Fact]
    public void WithLeadTime_RequiresDate()
    {
        var (_, error) = OrderScheduling.Resolve(null, [TwoDays], Store, TuesdayAt(10));
        Assert.Contains("escolha a data", error);
        Assert.NotNull(OrderScheduling.Resolve("amanhã", [TwoDays], Store, TuesdayAt(10)).Error);
        Assert.NotNull(OrderScheduling.Resolve("2026-12-03T11:00", [TwoDays], null, TuesdayAt(10)).Error);
    }

    [Fact]
    public void AcceptsIsoWithOffset()
    {
        var (ok, error) = OrderScheduling.Resolve("2026-12-03T14:00:00Z", [TwoDays], Store, TuesdayAt(10));
        Assert.Null(error);
        Assert.Equal(new DateTime(2026, 12, 3, 14, 0, 0, DateTimeKind.Utc), ok);
        Assert.Null(OrderScheduling.Resolve("2026-12-03T11:00:00-03:00", [TwoDays], Store, TuesdayAt(10)).Error);
    }

    [Fact]
    public void OvernightSchedule_AcceptsLateEvening()
    {
        var night = new StoreSchedulingInfo(Enumerable.Range(0, 7).Select(d => new ScheduleDayInfo(d, true, "18:00", "02:00")).ToList(), "", 30);
        Assert.True(OrderScheduling.IsOpenAt(night.PerDay, new DateTime(2026, 12, 3, 23, 0, 0)));
        Assert.False(OrderScheduling.IsOpenAt(night.PerDay, new DateTime(2026, 12, 3, 12, 0, 0)));
    }
}
