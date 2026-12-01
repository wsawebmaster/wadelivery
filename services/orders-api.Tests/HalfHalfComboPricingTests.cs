using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Orders.Api;
using Orders.Api.Models;

namespace Orders.Api.Tests;

/// <summary>Pizza meio a meio (cobra o sabor mais caro) e nome do combo montado pelo cardápio.</summary>
public class HalfHalfComboPricingTests
{
    private const string CatalogJson = """
    {
      "categories": [
        {
          "halfHalf": true,
          "items": [
            { "id": "calabresa", "name": "Calabresa", "price": 45 },
            { "id": "mussarela", "name": "Mussarela", "price": 40 },
            { "id": "portuguesa", "name": "Portuguesa", "price": 52 }
          ]
        },
        {
          "items": [
            { "id": "doce", "name": "Pizza de Chocolate", "price": 50 },
            { "id": "coca", "name": "Coca-Cola 2L", "price": 14 },
            { "id": "xburger", "name": "X-Burger", "price": 25 },
            { "id": "batata", "name": "Batata frita", "price": 15 },
            {
              "id": "combo1", "name": "Combo Casal", "price": 50,
              "comboItems": [
                { "productId": "xburger", "quantity": 2 },
                { "productId": "batata", "quantity": 1 },
                { "productId": "sumiu", "quantity": 1 }
              ]
            }
          ]
        }
      ]
    }
    """;

    private static CatalogPricingClient Client() =>
        new(new HttpClient(new Stub(CatalogJson)) { BaseAddress = new Uri("http://localhost/") },
            NullLogger<CatalogPricingClient>.Instance);

    [Fact]
    public async Task HalfHalf_ChargesMostExpensiveFlavor_AndBuildsName()
    {
        var items = new List<OrderItemDto> { new("mussarela", "qualquer", 1, 2, null, "portuguesa") };

        var (priced, total, error) = await Client().PriceItemsAsync(items, CancellationToken.None);

        Assert.Null(error);
        Assert.Equal(52m, priced[0].Price);
        Assert.Equal(104m, total);
        Assert.Equal("Meio a meio: Mussarela / Portuguesa", priced[0].Name);
        Assert.Equal("portuguesa", priced[0].HalfProductId);
    }

    [Fact]
    public async Task HalfHalf_KeepsCustomerNote()
    {
        var items = new List<OrderItemDto> { new("calabresa", "Calabresa (Sem cebola) (Obs.: bem assada)", 0, 1, null, "mussarela") };

        var (priced, _, error) = await Client().PriceItemsAsync(items, CancellationToken.None);

        Assert.Null(error);
        Assert.Equal(45m, priced[0].Price);
        Assert.Equal("Meio a meio: Calabresa / Mussarela (Sem cebola) (Obs.: bem assada)", priced[0].Name);
    }

    [Theory]
    [InlineData("calabresa", "doce")]    // segundo sabor fora de categoria meio a meio
    [InlineData("doce", "calabresa")]    // primeiro sabor fora
    [InlineData("calabresa", "calabresa")] // mesmo sabor
    [InlineData("calabresa", "nao-existe")]
    public async Task HalfHalf_RejectsInvalidCombination(string first, string second)
    {
        var items = new List<OrderItemDto> { new(first, "x", 1, 1, null, second) };

        var (_, _, error) = await Client().PriceItemsAsync(items, CancellationToken.None);

        Assert.NotNull(error);
    }

    [Fact]
    public async Task Combo_UsesComboPrice_AndListsItemsInName()
    {
        var items = new List<OrderItemDto> { new("combo1", "Combo Casal (Combo: 9x Caviar)", 1, 1) };

        var (priced, total, error) = await Client().PriceItemsAsync(items, CancellationToken.None);

        Assert.Null(error);
        Assert.Equal(50m, total);
        Assert.Equal("Combo Casal (Combo: 2x X-Burger + 1x Batata frita)", priced[0].Name);
        Assert.Null(priced[0].HalfProductId);
    }

    [Fact]
    public void ComboSummary_IsCappedToFitItemNameLimit()
    {
        var byId = Enumerable.Range(1, 10).ToDictionary(
            i => $"p{i}",
            i => new CatalogPricingClient.ProductPayload { Id = $"p{i}", Name = new string('a', 30) });
        var items = byId.Keys.Select(id => new CatalogPricingClient.ComboItemPayload { ProductId = id, Quantity = 1 });

        var summary = OrderItemNameBuilder.ComboSummary(items, byId);

        Assert.NotNull(summary);
        Assert.True(summary!.Length <= OrderItemNameBuilder.MaxComboSummaryLength);
        Assert.EndsWith("…", summary);
    }

    private sealed class Stub(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
    }
}
