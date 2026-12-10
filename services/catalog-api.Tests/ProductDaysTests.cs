using Catalog.Api.Services;

namespace Catalog.Api.Tests;

public class ProductDaysTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("6,3", "3,6")]
    [InlineData(" 3 , 3 ,0", "0,3")]
    [InlineData("0,1,2,3,4,5,6", null)]
    public void Normalize_SortsDedupesAndTreatsAllDaysAsNull(string? raw, string? expected)
    {
        var (value, error) = ProductDays.Normalize(raw);
        Assert.Null(error);
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("7")]
    [InlineData("-1")]
    [InlineData("seg")]
    public void Normalize_RejectsInvalidDays(string raw)
    {
        Assert.NotNull(ProductDays.Normalize(raw).Error);
    }

    [Fact]
    public void IsAvailableOn_UsesDayOfWeekNumbers()
    {
        Assert.True(ProductDays.IsAvailableOn("3,6", DayOfWeek.Wednesday));
        Assert.False(ProductDays.IsAvailableOn("3,6", DayOfWeek.Monday));
        Assert.True(ProductDays.IsAvailableOn(null, DayOfWeek.Monday));
        Assert.True(ProductDays.IsAvailableOn("lixo", DayOfWeek.Monday));
    }

    [Fact]
    public void Describe_JoinsNamesInPortuguese()
    {
        Assert.Equal("quarta e sábado", ProductDays.Describe("6,3"));
        Assert.Equal("segunda, quarta e sexta", ProductDays.Describe("1,3,5"));
        Assert.Equal("todos os dias", ProductDays.Describe(null));
    }
}
