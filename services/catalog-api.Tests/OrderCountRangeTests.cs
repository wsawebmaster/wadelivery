using Catalog.Api.Services;
using Xunit;

namespace Catalog.Api.Tests;

public class OrderCountRangeTests
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    [Fact]
    public void AcceptsTodayAndPastRanges()
    {
        Assert.Null(OrderCountRange.Parse("2026-12-10", "2026-12-10", Today, out var s, out var e));
        Assert.Equal(Today, s);
        Assert.Equal(Today, e);
        Assert.Null(OrderCountRange.Parse("2026-09-12", "2026-12-10", Today, out _, out _));
    }

    [Fact]
    public void FutureEndIsClampedToToday()
    {
        Assert.Null(OrderCountRange.Parse("2026-12-01", "2026-12-31", Today, out _, out var e));
        Assert.Equal(Today, e);
    }

    [Theory]
    [InlineData(null, "2026-12-10")]
    [InlineData("10/12/2026", "2026-12-10")]
    [InlineData("2026-12-10", "2026-12-01")]
    [InlineData("2026-12-11", "2026-12-12")]
    [InlineData("2024-01-01", "2026-12-10")]
    public void RejectsInvalidRanges(string? from, string? to) =>
        Assert.NotNull(OrderCountRange.Parse(from, to, Today, out _, out _));

    [Fact]
    public void SaoPauloDaysCoverWholeLocalDays()
    {
        var (start, end) = PlanCatalog.SaoPauloDaysUtc(new DateOnly(2026, 12, 9), new DateOnly(2026, 12, 9));
        Assert.Equal(new DateTime(2026, 12, 9, 3, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2026, 12, 10, 3, 0, 0, DateTimeKind.Utc), end);
        Assert.Equal(new DateOnly(2026, 12, 9), PlanCatalog.TodaySaoPaulo(new DateTime(2026, 12, 10, 2, 59, 0, DateTimeKind.Utc)));
    }
}

public class ClientSinceValidationTests
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026-08-01")]
    [InlineData("2026-12-10")]
    public void Accepts(string? value) => Assert.Null(Catalog.Api.CatalogInputValidation.ValidateClientSince(value, Today));

    [Theory]
    [InlineData("01/08/2026")]
    [InlineData("2026-12-11")]
    [InlineData("1999-12-31")]
    public void Rejects(string value) => Assert.NotNull(Catalog.Api.CatalogInputValidation.ValidateClientSince(value, Today));

    [Fact]
    public void EmptyClears() => Assert.Null(Catalog.Api.CatalogInputValidation.ParseClientSince(""));
}
