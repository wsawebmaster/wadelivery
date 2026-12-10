using Orders.Api;

namespace Orders.Api.Tests;

public class ProductDaysTests
{
    // 09/12/2026 é uma quarta-feira.
    private static readonly DateTime Wednesday = new(2026, 12, 9, 12, 0, 0);

    [Fact]
    public void FirstUnavailable_AllowsDishOfTheDay()
    {
        Assert.Null(ProductDays.FirstUnavailable([("Feijoada", "3,6")], Wednesday, scheduled: false));
    }

    [Fact]
    public void FirstUnavailable_RejectsDishOutsideItsDays()
    {
        var error = ProductDays.FirstUnavailable([("Feijoada", "3,6"), ("Lasanha", "4")], Wednesday, scheduled: false);
        Assert.NotNull(error);
        Assert.Contains("Lasanha", error);
        Assert.Contains("hoje", error);
        Assert.Contains("quinta", error);
    }

    [Fact]
    public void FirstUnavailable_ScheduledOrderMentionsChosenDay()
    {
        var error = ProductDays.FirstUnavailable([("Lasanha", "4")], Wednesday, scheduled: true);
        Assert.Contains("dia escolhido", error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0,1,2,3,4,5,6")]
    [InlineData("x")]
    public void IsAvailableOn_EmptyOrInvalidMeansEveryDay(string? days)
    {
        Assert.True(ProductDays.IsAvailableOn(days, DayOfWeek.Monday));
    }
}
