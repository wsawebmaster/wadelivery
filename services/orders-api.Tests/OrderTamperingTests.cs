using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Orders.Api;
using Orders.Api.Models;

namespace Orders.Api.Tests;

/// <summary>
/// Pedido adulterado no navegador: o servidor não pode aceitar nome de item nem taxa de entrega
/// vindos do cliente (só o que o cardápio e a cotação calculam).
/// </summary>
public class OrderTamperingTests
{
    private const string CatalogJson = """
    {
      "categories": [
        {
          "items": [
            { "id": "1", "name": "Milho", "price": 3 },
            { "id": "2", "name": "Batata com Bacon", "price": 55 },
            { "id": "3", "name": "Batata Frita", "price": 20, "priceMedia": 20, "priceInteira": 30 },
            {
              "id": "4", "name": "X Bacon", "price": 25,
              "modifierGroups": [
                { "id": "g", "name": "Adicionais", "min": 0, "max": 10,
                  "options": [ { "id": "o-bacon", "name": "Bacon extra", "priceDelta": 8 }, { "id": "o-molho", "name": "Molho da casa", "priceDelta": 0 } ] }
              ]
            }
          ]
        }
      ]
    }
    """;

    private sealed class RouteStub(Dictionary<string, (HttpStatusCode Status, string Json)> routes) : HttpMessageHandler
    {
        public string? LastQuoteBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            if (path == "api/v1/delivery/quote" && request.Content is not null)
                LastQuoteBody = await request.Content.ReadAsStringAsync(ct);
            var (status, json) = routes.TryGetValue(path, out var r) ? r : (HttpStatusCode.NotFound, "{}");
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static (CatalogPricingClient Client, RouteStub Stub) Client(string storeJson, (HttpStatusCode, string)? quote = null)
    {
        var routes = new Dictionary<string, (HttpStatusCode, string)>
        {
            ["api/v1/catalog"] = (HttpStatusCode.OK, CatalogJson),
            ["api/v1/store"] = (HttpStatusCode.OK, storeJson),
        };
        if (quote is not null) routes["api/v1/delivery/quote"] = quote.Value;
        var stub = new RouteStub(routes);
        return (new CatalogPricingClient(new HttpClient(stub) { BaseAddress = new Uri("http://localhost/") }, NullLogger<CatalogPricingClient>.Instance), stub);
    }

    private const string StoreNoDelivery = """{ "breadOptions": [ { "label": "Pão australiano" } ] }""";
    private const string StoreKm = """{ "latitude": -21.1, "longitude": -47.8, "deliveryFeePerKm": 2.5, "minDeliveryFee": 4 }""";

    // ── Nome do item ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Item_name_comes_from_the_product_charged_not_from_the_browser()
    {
        var (client, _) = Client(StoreNoDelivery);
        var (priced, total, error) = await client.PriceItemsAsync(
            [new OrderItemDto("1", "Batata com Bacon (Adic. Picanha extra +30,00)", 55, 1)], CancellationToken.None);

        Assert.Null(error);
        Assert.Equal("Milho", priced[0].Name);
        Assert.Equal(3m, priced[0].Price);
        Assert.Equal(3m, total);
    }

    [Fact]
    public async Task Name_keeps_size_bread_removals_and_note_but_only_charged_addons()
    {
        var (client, _) = Client(StoreNoDelivery);
        var (priced, _, error) = await client.PriceItemsAsync(
        [
            new OrderItemDto("4", "X Bacon (Pão australiano) (Sem cebola; Adic. Bacon extra +8,00; Adic. Picanha +30,00; Molho da casa) (Obs.: bem passado)", 0, 1,
                [new OrderItemModifierDto("g", "o-bacon", "Bacon extra", 0), new OrderItemModifierDto("g", "o-molho", "Molho da casa", 0)]),
            new OrderItemDto("3", "Batata Frita (Inteira)", 0, 1),
            new OrderItemDto("1", "Milho (Inteira) (Picanha 1kg)", 0, 1),
        ], CancellationToken.None);

        Assert.Null(error);
        Assert.Equal("X Bacon (Pão australiano) (Sem cebola; Adic. Bacon extra +8,00; Molho da casa) (Obs.: bem passado)", priced[0].Name);
        Assert.Equal(33m, priced[0].Price);
        Assert.Equal("Batata Frita (Inteira)", priced[1].Name);
        Assert.Equal(30m, priced[1].Price);
        Assert.Equal("Milho", priced[2].Name); // tamanho que o produto não tem e texto solto saem
    }

    [Fact]
    public void Default_breads_are_accepted_when_the_store_has_none()
    {
        var product = new CatalogPricingClient.ProductPayload { Id = "9", Name = "X Salada", Price = 20 };
        Assert.Equal("X Salada (Pão francês)", OrderItemNameBuilder.Build(product, "X Salada (Pão francês)", [], null));
        Assert.Equal("X Salada (Prensado)", OrderItemNameBuilder.Build(product, "X Salada (Prensado)", [], ["Pão australiano"]));
    }

    // ── Taxa de entrega ──────────────────────────────────────────────────────

    private static CreateOrderRequest DeliveryOrder(decimal clientFee) =>
        DineInValidationTests.Delivery() with { DeliveryFee = clientFee, Cep = "01310100", Number = "900", City = "São Paulo", State = "SP" };

    [Fact]
    public async Task Out_of_range_address_is_refused_even_with_a_fee_from_the_browser()
    {
        var (client, _) = Client(StoreKm, (HttpStatusCode.OK, """{ "ok": false, "withinRange": false, "error": "Fora da área de entrega (máx. 10.00 km). Distância: 292.64 km.", "fee": 0 }"""));
        var (fee, error) = await client.QuoteDeliveryAsync(DeliveryOrder(0.5m), CancellationToken.None);
        Assert.Equal(0m, fee);
        Assert.Contains("Fora da área", error);
    }

    [Fact]
    public async Task Quote_failure_refuses_instead_of_trusting_the_browser_fee()
    {
        var (client, _) = Client(StoreKm, (HttpStatusCode.InternalServerError, "{}"));
        var (_, error) = await client.QuoteDeliveryAsync(DeliveryOrder(0.5m), CancellationToken.None);
        Assert.Equal(CatalogPricingClient.DeliveryUnavailableMessage, error);
    }

    [Fact]
    public async Task Fee_comes_from_the_server_quote_and_client_coordinates_are_not_forwarded()
    {
        var (client, stub) = Client(StoreKm, (HttpStatusCode.OK, """{ "ok": true, "withinRange": true, "fee": 7.2 }"""));
        var order = DeliveryOrder(0.5m) with { CustomerLatitude = -21.1, CustomerLongitude = -47.8 };
        var (fee, error) = await client.QuoteDeliveryAsync(order, CancellationToken.None);

        Assert.Null(error);
        Assert.Equal(7.5m, fee); // arredondada para cima em R$ 0,50
        Assert.NotNull(stub.LastQuoteBody);
        Assert.DoesNotContain("latitude", stub.LastQuoteBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Unknown_neighborhood_is_refused_even_with_a_fee_from_the_browser()
    {
        var (client, _) = Client("""{ "deliveryFees": { "Centro": 6 } }""");
        var (_, error) = await client.QuoteDeliveryAsync(DeliveryOrder(0.5m) with { Neighborhood = "Bairro Distante" }, CancellationToken.None);
        Assert.Contains("área de entrega", error);
    }

    [Fact]
    public async Task Store_without_fee_table_uses_its_own_minimum_fee()
    {
        var (client, _) = Client("""{ "minDeliveryFee": 5 }""");
        var (fee, error) = await client.QuoteDeliveryAsync(DeliveryOrder(0.5m) with { Neighborhood = "Qualquer" }, CancellationToken.None);
        Assert.Null(error);
        Assert.Equal(5m, fee);
    }
}
