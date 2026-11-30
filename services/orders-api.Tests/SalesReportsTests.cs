using System.Text.Json;
using Orders.Api;
using Orders.Api.Data;
using Orders.Api.Models;
using Xunit;

namespace Orders.Api.Tests;

public class SalesReportsTests
{
    private static OrderEntity Order(
        DateTime at, decimal items, decimal fee = 0m, string status = "Delivered", string fulfillment = "delivery",
        string? source = null, string phone = "11999990000", string name = "Ana", string payment = "Pix",
        params (string Name, decimal Price, int Qty)[] lines) => new()
    {
        OrderId = Guid.NewGuid().ToString("N"),
        StoreId = 1,
        CreatedAtUtc = at,
        ItemsTotal = items,
        DeliveryFee = fee,
        Status = status,
        FulfillmentType = fulfillment,
        OrderSource = source,
        CustomerPhone = phone,
        CustomerName = name,
        PaymentMethod = payment,
        ItemsJson = JsonSerializer.Serialize(lines.Select(l => new OrderItemDto(null, l.Name, l.Price, l.Qty)).ToList(),
            new JsonSerializerOptions(JsonSerializerDefaults.Web)),
    };

    private static DashboardAnalytics.Range Range(DateTime from, DateTime to) => new(from, to, 7, "7", "7 dias");

    [Fact]
    public void Summary_ignores_cancelled_orders_and_counts_unique_customers()
    {
        var at = new DateTime(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc);
        var orders = new[]
        {
            Order(at, 40m, 5m, lines: [("X-Burger", 20m, 2)]),
            Order(at, 30m, 0m, phone: "+55 (11) 99999-0000", lines: [("X-Salada", 30m, 1)]),
            Order(at, 100m, 0m, status: "Cancelled", phone: "11888880000", lines: [("Combo", 100m, 1)]),
        };

        var s = SalesReports.Summarize(orders);

        Assert.Equal(2, s.Orders);
        Assert.Equal(75m, s.Revenue);
        Assert.Equal(37.5m, s.AverageTicket);
        Assert.Equal(3, s.ItemsSold);
        Assert.Equal(1, s.UniqueCustomers); // mesmo telefone com e sem +55
        Assert.Equal(1, s.CancelledOrders);
        Assert.Equal(100m, s.CancelledAmount);
    }

    [Fact]
    public void Channels_follow_order_source_and_fulfillment()
    {
        var at = new DateTime(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc);
        Assert.Equal("mesa_qr", SalesReports.Channel(Order(at, 1, fulfillment: "dine_in", source: "customer_qr")).Key);
        Assert.Equal("mesa_garcom", SalesReports.Channel(Order(at, 1, fulfillment: "dine_in", source: "waiter_panel")).Key);
        Assert.Equal("balcao", SalesReports.Channel(Order(at, 1, fulfillment: "pickup", source: "balcao")).Key);
        Assert.Equal("telefone", SalesReports.Channel(Order(at, 1, source: "telefone")).Key);
        Assert.Equal("online_retirada", SalesReports.Channel(Order(at, 1, fulfillment: "pickup")).Key);
        Assert.Equal("online_entrega", SalesReports.Channel(Order(at, 1)).Key);
    }

    [Fact]
    public void Report_groups_by_hour_and_weekday_in_store_time_zone()
    {
        // 2026-11-20 (sexta) 23:30 UTC = 20:30 em São Paulo.
        var at = new DateTime(2026, 11, 20, 23, 30, 0, DateTimeKind.Utc);
        var report = SalesReports.Build(
            [Order(at, 50m, lines: [("Pizza", 50m, 1)])],
            [Order(at.AddDays(-7), 25m, lines: [("Pizza", 25m, 1)])],
            Range(at.AddDays(-6), at.AddHours(1)));

        Assert.Equal(1, report.ByHour[20].Orders);
        Assert.Equal(1, report.ByWeekday[5].Orders); // sexta
        Assert.Equal(50m, report.Summary.Revenue);
        Assert.Equal(25m, report.Previous.Revenue);
        Assert.Equal(100m, report.TopProducts.Single().Share);
    }

    [Fact]
    public void Report_includes_daily_status_neighborhoods_and_cancel_reasons()
    {
        // 15:00 UTC = 12:00 em São Paulo, dia 20/11.
        var at = new DateTime(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc);
        var delivery = Order(at, 40m, 5m, lines: [("X", 40m, 1)]);
        delivery.Neighborhood = "Centro";
        var pickup = Order(at, 20m, fulfillment: "pickup", lines: [("Y", 20m, 1)]);
        var open = Order(at, 10m, status: "Preparing", lines: [("Z", 10m, 1)]);
        open.Neighborhood = "Centro";
        var cancelled = Order(at, 99m, status: "Cancelled", lines: [("W", 99m, 1)]);
        cancelled.CancellationReason = "Cliente desistiu";

        var report = SalesReports.Build([delivery, pickup, open, cancelled], [], Range(at.AddDays(-1), at.AddHours(1)));

        Assert.Equal(1, report.OpenOrders);
        Assert.Equal(2, report.DailySales.Count); // 19 e 20/11
        var day20 = report.DailySales.Single(d => d.Date == "2026-11-20");
        Assert.Equal(3, day20.Orders);           // sem o cancelado
        Assert.Equal(75m, day20.Revenue);
        Assert.Equal(1, report.ByStatus.Single(s => s.Status == "Cancelled").Count);
        var centro = Assert.Single(report.TopNeighborhoods); // retirada fica de fora
        Assert.Equal(2, centro.Count);
        Assert.Equal("Cliente desistiu", Assert.Single(report.ByCancellationReason).Name);
    }

    [Fact]
    public void Ranking_groups_items_ignoring_customer_notes()
    {
        var at = new DateTime(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc);
        var report = SalesReports.Build(
            [Order(at, 30m, lines: [("X Salada (Pão francês)", 15m, 1), ("X Salada (Pão francês) (Obs.: sem cebola)", 15m, 1)])],
            [], Range(at.AddDays(-1), at.AddHours(1)));
        var item = Assert.Single(report.TopProducts);
        Assert.Equal("X Salada (Pão francês)", item.Name);
        Assert.Equal(2, item.Quantity);
    }

    [Fact]
    public void Previous_range_has_same_length_and_ends_before_current()
    {
        var from = new DateTime(2026, 11, 20, 3, 0, 0, DateTimeKind.Utc);
        var to = new DateTime(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc);
        var (pf, pt) = SalesReports.PreviousRange(Range(from, to));
        Assert.True(pt < from);
        Assert.Equal(to - from, pt - pf);
    }

    [Fact]
    public void Inactive_lists_customers_without_orders_for_the_window_best_first()
    {
        var now = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        SalesReports.CustomerOrderRow Row(string name, string phone, int daysAgo, decimal total, string item) =>
            new(name, phone, now.AddDays(-daysAgo), total,
                JsonSerializer.Serialize(new[] { new OrderItemDto(null, item, total, 1) }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

        var rows = new[]
        {
            Row("Ana", "11999990000", 45, 50m, "X-Burger"),
            Row("Ana Souza", "5511999990000", 40, 60m, "X-Burger (Pão francês) (Obs.: sem cebola)"),   // mesma cliente (+55)
            Row("Bruno", "11988880000", 5, 30m, "Pizza"),            // ativo
            Row("Carla", "11977770000", 90, 200m, "Combo"),
            Row("Sem telefone", "123", 90, 10m, "Suco"),             // ignorado
        };

        var result = SalesReports.Inactive(rows, 30, 365, 50, now);

        Assert.Equal(1, result.ActiveCustomers);
        Assert.Equal(2, result.InactiveCustomers);
        Assert.Equal("Carla", result.Customers[0].Name);              // maior gasto primeiro
        var ana = result.Customers[1];
        Assert.Equal("Ana Souza", ana.Name);                          // nome do pedido mais recente
        Assert.Equal("11999990000", ana.Phone);
        Assert.Equal(2, ana.Orders);
        Assert.Equal(110m, ana.TotalSpent);
        Assert.Equal(40, ana.DaysSinceLastOrder);
        Assert.Equal("X-Burger", ana.FavoriteItem);
    }
}
