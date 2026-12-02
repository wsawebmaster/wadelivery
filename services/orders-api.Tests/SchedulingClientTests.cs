using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Orders.Api;
using Orders.Api.Models;

namespace Orders.Api.Tests;

/// <summary>Encomendas no cliente do catálogo: sem custo extra para pedidos comuns e falhas sem bloquear pedidos comuns.</summary>
public class SchedulingClientTests
{
    private const string Catalog = """
    { "categories": [ { "items": [
      { "id": "bolo", "name": "Bolo", "price": 100, "leadTimeValue": 2, "leadTimeUnit": "days" },
      { "id": "fatia", "name": "Fatia", "price": 10 }
    ] } ] }
    """;

    private const string Store = """
    { "schedule": { "perDay": [ { "day": 1, "enabled": true, "open": "09:00", "close": "18:00" } ] },
      "orderCutoff": "18:00", "maxAdvanceDays": 30, "acceptScheduledOrders": false }
    """;

    private sealed class Stub : HttpMessageHandler
    {
        public int CatalogCalls;
        public int StoreCalls;
        public bool FailCatalog;
        public string? StoreBody;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/catalog")) { CatalogCalls++; if (FailCatalog) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)); }
            if (path.EndsWith("/store")) StoreCalls++;
            var body = path.EndsWith("/catalog") ? Catalog : (StoreBody ?? Store);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static (CatalogPricingClient Client, Stub Stub) Create()
    {
        var stub = new Stub();
        return (new CatalogPricingClient(new HttpClient(stub) { BaseAddress = new Uri("http://localhost/") }, NullLogger<CatalogPricingClient>.Instance), stub);
    }

    [Fact]
    public async Task RegularOrder_ReusesCatalog_AndSkipsStoreLookup()
    {
        var (client, stub) = Create();
        var (priced, _, error) = await client.PriceItemsAsync([new OrderItemDto("fatia", "Fatia", 10, 1)], CancellationToken.None);
        Assert.Null(error);
        var storeCallsAfterPricing = stub.StoreCalls;

        var (leads, store) = await client.GetSchedulingAsync(priced.Select(i => i.ProductId), CancellationToken.None);

        Assert.Empty(leads);
        Assert.Null(store);
        Assert.Equal(1, stub.CatalogCalls);                    // uma leitura do cardápio por pedido
        Assert.Equal(storeCallsAfterPricing, stub.StoreCalls); // pedido comum não consulta a loja de novo
        Assert.Equal((null, null), OrderScheduling.Resolve(null, leads, store, DateTime.UtcNow));
    }

    [Fact]
    public async Task LeadItem_ReadsStoreRules_IncludingPause()
    {
        var (client, _) = Create();
        await client.PriceItemsAsync([new OrderItemDto("bolo", "Bolo", 1, 1)], CancellationToken.None);
        var (leads, store) = await client.GetSchedulingAsync(["bolo"], CancellationToken.None);
        Assert.Single(leads);
        Assert.NotNull(store);
        Assert.False(store!.Accepting);
    }

    [Fact]
    public async Task LeadItem_WithoutToggle_DefaultsToPaused()
    {
        // Catálogo antigo/sem a chave: encomendas ficam pausadas (padrão novo).
        var (client, stub) = Create();
        stub.StoreBody = """
        { "schedule": { "perDay": [ { "day": 1, "enabled": true, "open": "09:00", "close": "18:00" } ] },
          "orderCutoff": "18:00", "maxAdvanceDays": 30 }
        """;
        await client.PriceItemsAsync([new OrderItemDto("bolo", "Bolo", 1, 1)], CancellationToken.None);
        var (_, store) = await client.GetSchedulingAsync(["bolo"], CancellationToken.None);
        Assert.NotNull(store);
        Assert.False(store!.Accepting);
    }

    [Fact]
    public async Task LeadItem_ExplicitTrue_KeepsAccepting()
    {
        var (client, stub) = Create();
        stub.StoreBody = Store.Replace("\"acceptScheduledOrders\": false", "\"acceptScheduledOrders\": true");
        await client.PriceItemsAsync([new OrderItemDto("bolo", "Bolo", 1, 1)], CancellationToken.None);
        var (_, store) = await client.GetSchedulingAsync(["bolo"], CancellationToken.None);
        Assert.NotNull(store);
        Assert.True(store!.Accepting);
    }

    [Fact]
    public async Task CatalogFailure_DoesNotBlockRegularOrders()
    {
        var (client, stub) = Create();
        stub.FailCatalog = true;
        var (leads, store) = await client.GetSchedulingAsync(["fatia"], CancellationToken.None);
        Assert.Empty(leads);
        Assert.Equal((null, null), OrderScheduling.Resolve(null, leads, store, DateTime.UtcNow));
    }
}
