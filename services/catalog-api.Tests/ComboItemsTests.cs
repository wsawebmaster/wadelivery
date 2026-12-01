using Catalog.Api.Models;
using Catalog.Api.Services;

namespace Catalog.Api.Tests;

public class ComboItemsTests
{
    [Fact]
    public void Normalize_MergesRepeated_RemovesSelf_AndClampsQuantity()
    {
        var list = ComboItems.Normalize(
        [
            new("xburger", 1),
            new("XBURGER", 2),
            new("combo1", 1),
            new("batata", 50),
            new(" ", 1)
        ], selfId: "combo1");

        Assert.NotNull(list);
        Assert.Equal(2, list!.Count);
        Assert.Equal(3, list.Single(i => i.ProductId.Equals("xburger", StringComparison.OrdinalIgnoreCase)).Quantity);
        Assert.Equal(ComboItems.MaxQuantity, list.Single(i => i.ProductId == "batata").Quantity);
    }

    [Fact]
    public void Normalize_EmptyBecomesNull()
    {
        Assert.Null(ComboItems.Normalize([]));
        Assert.Null(ComboItems.Normalize([new("combo1", 1)], selfId: "combo1"));
        Assert.Null(ComboItems.Serialize([]));
    }

    [Fact]
    public void SerializeAndDeserialize_RoundTrip()
    {
        var json = ComboItems.Serialize([new("xburger", 2), new("batata", 1)]);
        var back = ComboItems.Deserialize(json);

        Assert.NotNull(back);
        Assert.Equal([new ComboItemDto("xburger", 2), new ComboItemDto("batata", 1)], back!);
        Assert.Null(ComboItems.Deserialize("not json"));
        Assert.Null(ComboItems.Deserialize(null));
    }

    [Fact]
    public void Validate_RejectsBadIdsQuantitiesAndTooManyItems()
    {
        Assert.Null(ComboItems.Validate(null));
        Assert.Null(ComboItems.Validate([new("xburger", 1)]));
        Assert.NotNull(ComboItems.Validate([new("<script>", 1)]));
        Assert.NotNull(ComboItems.Validate([new("xburger", 0)]));
        Assert.NotNull(ComboItems.Validate([new("xburger", 11)]));
        Assert.NotNull(ComboItems.Validate(Enumerable.Range(1, 11).Select(i => new ComboItemDto($"p{i}", 1))));
    }

    [Theory]
    [InlineData("pizzaria", "Pizzas", true)]
    [InlineData("pizzaria", " pizzas ", true)]
    [InlineData("pizzaria", "Bebidas", false)]
    [InlineData("hamburgueria", "Pizzas", false)]
    [InlineData(null, "Pizzas", false)]
    public void HalfHalfByDefault_OnlyPizzaCategoryOfPizzerias(string? segment, string title, bool expected)
    {
        Assert.Equal(expected, SampleCatalog.HalfHalfByDefault(segment, title));
    }
}
