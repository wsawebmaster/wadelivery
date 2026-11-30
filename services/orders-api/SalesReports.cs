using Orders.Api.Data;
using Orders.Api.Models;

namespace Orders.Api;

public sealed record SalesSummaryDto(
    int Orders,
    decimal Revenue,
    decimal ItemsRevenue,
    decimal DeliveryRevenue,
    decimal AverageTicket,
    int ItemsSold,
    int UniqueCustomers,
    int CancelledOrders,
    decimal CancelledAmount);

public sealed record ChannelSalesDto(string Key, string Label, int Orders, decimal Revenue);
public sealed record HourSalesDto(int Hour, int Orders, decimal Revenue);
public sealed record WeekdaySalesDto(int Day, string Label, int Orders, decimal Revenue);
public sealed record ProductSalesDto(string Name, int Quantity, decimal Revenue, decimal Share);

public sealed record SalesReportResponse(
    string Period,
    string PeriodLabel,
    DateTime FromUtc,
    DateTime ToUtc,
    SalesSummaryDto Summary,
    SalesSummaryDto Previous,
    DateTime PreviousFromUtc,
    DateTime PreviousToUtc,
    List<ChannelSalesDto> ByChannel,
    List<HourSalesDto> ByHour,
    List<WeekdaySalesDto> ByWeekday,
    List<ProductSalesDto> TopProducts,
    List<ChannelSalesDto> ByPayment,
    // Operação (dashboard unificado do lojista)
    int OpenOrders,
    List<DailySalesDto> DailySales,
    List<StatusCountDto> ByStatus,
    List<NamedCountDto> TopNeighborhoods,
    List<NamedCountDto> ByCancellationReason);

public sealed record InactiveCustomerDto(
    string Name,
    string Phone,
    DateTime LastOrderAtUtc,
    int DaysSinceLastOrder,
    int Orders,
    decimal TotalSpent,
    string? FavoriteItem);

public sealed record InactiveCustomersResponse(
    int Days,
    int LookbackDays,
    int ActiveCustomers,
    int InactiveCustomers,
    List<InactiveCustomerDto> Customers);

/// <summary>
/// Relatórios de vendas do painel do lojista. Vendas = pedidos não cancelados (total = itens +
/// taxa de entrega). Canais pela origem do pedido; horários e dias da semana no fuso da loja.
/// </summary>
public static class SalesReports
{
    private static readonly string[] WeekdayLabels = ["Domingo", "Segunda", "Terça", "Quarta", "Quinta", "Sexta", "Sábado"];

    /// <summary>Período anterior de mesma duração (hoje até agora → ontem até a mesma hora).</summary>
    public static (DateTime FromUtc, DateTime ToUtc) PreviousRange(DashboardAnalytics.Range range)
    {
        var length = range.ToUtc - range.FromUtc;
        return (range.FromUtc - length - TimeSpan.FromTicks(1), range.FromUtc - TimeSpan.FromTicks(1));
    }

    /// <summary>Canal de venda pela origem e tipo do pedido.</summary>
    public static (string Key, string Label) Channel(OrderEntity order)
    {
        var source = (order.OrderSource ?? "").Trim().ToLowerInvariant();
        var fulfillment = (order.FulfillmentType ?? "").Trim().ToLowerInvariant();
        if (fulfillment == "dine_in")
        {
            return source switch
            {
                "customer_qr" => ("mesa_qr", "Mesa · QR Code"),
                "waiter_panel" or "admin_panel" => ("mesa_garcom", "Mesa · garçom"),
                _ => ("mesa", "Mesa"),
            };
        }

        return source switch
        {
            "balcao" => ("balcao", "Balcão"),
            "telefone" => ("telefone", "Telefone"),
            "delivery" => ("delivery_equipe", "Delivery · equipe"),
            _ => OrderStatus.IsPickup(order.FulfillmentType)
                ? ("online_retirada", "Cardápio online · retirada")
                : ("online_entrega", "Cardápio online · entrega"),
        };
    }

    public static SalesSummaryDto Summarize(IReadOnlyCollection<OrderEntity> orders)
    {
        var valid = orders.Where(o => o.Status != OrderStatus.Cancelled).ToList();
        var cancelled = orders.Where(o => o.Status == OrderStatus.Cancelled).ToList();
        var revenue = valid.Sum(o => o.ItemsTotal + o.DeliveryFee);
        var items = valid.Sum(o => OrderMapping.DeserializeItems(o.ItemsJson).Sum(i => Math.Max(0, i.Quantity)));
        var customers = valid
            .Where(o => !string.Equals(o.FulfillmentType, "dine_in", StringComparison.OrdinalIgnoreCase))
            .Select(o => PhoneKey(o.CustomerPhone))
            .Where(p => p.Length >= 8)
            .Distinct()
            .Count();
        return new SalesSummaryDto(
            valid.Count,
            revenue,
            valid.Sum(o => o.ItemsTotal),
            valid.Sum(o => o.DeliveryFee),
            valid.Count == 0 ? 0 : Math.Round(revenue / valid.Count, 2),
            items,
            customers,
            cancelled.Count,
            cancelled.Sum(o => o.ItemsTotal + o.DeliveryFee));
    }

    public static SalesReportResponse Build(
        IReadOnlyCollection<OrderEntity> orders,
        IReadOnlyCollection<OrderEntity> previousOrders,
        DashboardAnalytics.Range range)
    {
        var valid = orders.Where(o => o.Status != OrderStatus.Cancelled).ToList();
        var revenue = valid.Sum(o => o.ItemsTotal + o.DeliveryFee);

        var channels = valid
            .GroupBy(Channel)
            .Select(g => new ChannelSalesDto(g.Key.Key, g.Key.Label, g.Count(), g.Sum(o => o.ItemsTotal + o.DeliveryFee)))
            .OrderByDescending(c => c.Revenue)
            .ToList();

        var byHour = Enumerable.Range(0, 24).Select(h => new HourSalesDto(h, 0, 0m)).ToArray();
        var byWeekday = Enumerable.Range(0, 7).Select(d => new WeekdaySalesDto(d, WeekdayLabels[d], 0, 0m)).ToArray();
        foreach (var o in valid)
        {
            var local = DashboardAnalytics.ToAppLocal(o.CreatedAtUtc);
            var total = o.ItemsTotal + o.DeliveryFee;
            var h = byHour[local.Hour];
            byHour[local.Hour] = h with { Orders = h.Orders + 1, Revenue = h.Revenue + total };
            var day = (int)local.DayOfWeek;
            var w = byWeekday[day];
            byWeekday[day] = w with { Orders = w.Orders + 1, Revenue = w.Revenue + total };
        }

        var products = new Dictionary<string, (int Qty, decimal Revenue)>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in valid)
        {
            foreach (var item in OrderMapping.DeserializeItems(o.ItemsJson))
            {
                var name = string.IsNullOrWhiteSpace(item.Name) ? "Item" : WithoutNotes(item.Name);
                var qty = Math.Max(0, item.Quantity);
                products[name] = products.TryGetValue(name, out var cur)
                    ? (cur.Qty + qty, cur.Revenue + item.Price * qty)
                    : (qty, item.Price * qty);
            }
        }
        var itemsRevenue = products.Values.Sum(v => v.Revenue);
        var topProducts = products
            .Select(kv => new ProductSalesDto(kv.Key, kv.Value.Qty, kv.Value.Revenue,
                itemsRevenue == 0 ? 0 : Math.Round(kv.Value.Revenue / itemsRevenue * 100m, 1)))
            .OrderByDescending(p => p.Revenue)
            .ThenByDescending(p => p.Quantity)
            .Take(15)
            .ToList();

        var payments = valid
            .GroupBy(o => string.IsNullOrWhiteSpace(o.PaymentMethod) ? "Não informado" : o.PaymentMethod.Trim())
            .Select(g => new ChannelSalesDto(g.Key.ToLowerInvariant(), g.Key, g.Count(), g.Sum(o => o.ItemsTotal + o.DeliveryFee)))
            .OrderByDescending(p => p.Revenue)
            .ToList();

        // Vendas por dia (sem cancelados), do primeiro ao último dia do período no fuso da loja.
        var daily = new List<DailySalesDto>();
        var firstDay = DashboardAnalytics.ToAppLocal(range.FromUtc).Date;
        var lastDay = DashboardAnalytics.ToAppLocal(range.ToUtc).Date;
        var byDay = valid
            .GroupBy(o => DashboardAnalytics.ToAppLocal(o.CreatedAtUtc).Date)
            .ToDictionary(g => g.Key, g => (Orders: g.Count(), Revenue: g.Sum(o => o.ItemsTotal + o.DeliveryFee)));
        for (var d = firstDay; d <= lastDay; d = d.AddDays(1))
        {
            var hit = byDay.GetValueOrDefault(d);
            daily.Add(new DailySalesDto(d.ToString("yyyy-MM-dd"), hit.Orders, hit.Revenue));
        }

        // Status de todos os pedidos do período (inclui cancelados e em aberto).
        var statusCounts = orders.GroupBy(o => o.Status).ToDictionary(g => g.Key, g => g.Count());
        var byStatus = OrderStatus.All
            .Select(s => new StatusCountDto(s, OrderStatus.Label(s), statusCounts.GetValueOrDefault(s)))
            .ToList();

        // Bairros: só entregas válidas.
        var neighborhoods = valid
            .Where(o => !OrderStatus.IsPickup(o.FulfillmentType) && !string.Equals(o.FulfillmentType, "dine_in", StringComparison.OrdinalIgnoreCase))
            .GroupBy(o => string.IsNullOrWhiteSpace(o.Neighborhood)
                ? OrderMapping.InferNeighborhood(o.Address) ?? "Não informado"
                : o.Neighborhood!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new NamedCountDto(g.Key, g.Count(), g.Sum(o => o.ItemsTotal + o.DeliveryFee)))
            .OrderByDescending(n => n.Count)
            .ThenByDescending(n => n.Revenue)
            .Take(8)
            .ToList();

        var cancelReasons = orders
            .Where(o => o.Status == OrderStatus.Cancelled)
            .GroupBy(DashboardAnalytics.CancellationReasonLabel)
            .Select(g => new NamedCountDto(g.Key, g.Count(), g.Sum(o => o.ItemsTotal + o.DeliveryFee)))
            .OrderByDescending(r => r.Count)
            .ThenByDescending(r => r.Revenue)
            .Take(8)
            .ToList();

        var previous = PreviousRange(range);
        return new SalesReportResponse(
            range.Period,
            range.PeriodLabel,
            range.FromUtc,
            range.ToUtc,
            Summarize(orders),
            Summarize(previousOrders),
            previous.FromUtc,
            previous.ToUtc,
            channels,
            byHour.ToList(),
            byWeekday.ToList(),
            topProducts,
            payments,
            orders.Count(o => !OrderStatus.IsTerminal(o.Status)),
            daily,
            byStatus,
            neighborhoods,
            cancelReasons);
    }

    /// <summary>Nome do item sem a observação do cliente: "X (Pão francês) (Obs.: sem cebola)" → "X (Pão francês)".</summary>
    public static string WithoutNotes(string? name)
    {
        var text = (name ?? "").Trim();
        var cut = text.IndexOf(" (Obs.", StringComparison.OrdinalIgnoreCase);
        return cut > 0 ? text[..cut].Trim() : text;
    }

    /// <summary>Nome do produto sem opção/observação: "Hot Dog (Prensado) (Obs.: …)" → "Hot Dog".</summary>
    public static string BaseProductName(string? name)
    {
        var text = (name ?? "").Trim();
        var cut = text.IndexOf(" (", StringComparison.Ordinal);
        return cut > 0 ? text[..cut].Trim() : text;
    }

    /// <summary>Telefone só com dígitos e sem o DDI 55 (mesma pessoa com ou sem +55).</summary>
    public static string PhoneKey(string? phone)
    {
        var digits = OrderValidation.DigitsOnly(phone ?? "");
        if (digits.Length is 12 or 13 && digits.StartsWith("55", StringComparison.Ordinal))
            digits = digits[2..];
        return digits;
    }

    public sealed record CustomerOrderRow(string CustomerName, string CustomerPhone, DateTime CreatedAtUtc, decimal Total, string ItemsJson);

    /// <summary>
    /// Clientes (por telefone) cujo último pedido não cancelado foi há <paramref name="days"/> dias
    /// ou mais. Mesa fica de fora (sem telefone). Melhores clientes primeiro (total gasto).
    /// </summary>
    public static InactiveCustomersResponse Inactive(
        IEnumerable<CustomerOrderRow> rows,
        int days,
        int lookbackDays,
        int limit,
        DateTime nowUtc)
    {
        var cutoff = nowUtc.AddDays(-days);
        var customers = rows
            .Select(r => (Row: r, Key: PhoneKey(r.CustomerPhone)))
            .Where(x => x.Key.Length >= 10)
            .GroupBy(x => x.Key)
            .Select(g =>
            {
                var ordered = g.OrderByDescending(x => x.Row.CreatedAtUtc).ToList();
                var last = ordered[0].Row;
                var favorite = ordered
                    .SelectMany(x => OrderMapping.DeserializeItems(x.Row.ItemsJson))
                    .Where(i => !string.IsNullOrWhiteSpace(i.Name))
                    .GroupBy(i => BaseProductName(i.Name), StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(i => i.Sum(x => x.Quantity))
                    .Select(i => i.Key)
                    .FirstOrDefault();
                var name = ordered.Select(x => x.Row.CustomerName?.Trim()).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "Cliente";
                return new InactiveCustomerDto(
                    name,
                    g.Key,
                    last.CreatedAtUtc,
                    Math.Max(0, (int)Math.Floor((nowUtc - last.CreatedAtUtc).TotalDays)),
                    ordered.Count,
                    ordered.Sum(x => x.Row.Total),
                    favorite);
            })
            .ToList();

        var inactive = customers
            .Where(c => c.LastOrderAtUtc <= cutoff)
            .OrderByDescending(c => c.TotalSpent)
            .ThenByDescending(c => c.Orders)
            .ToList();

        return new InactiveCustomersResponse(
            days,
            lookbackDays,
            customers.Count - inactive.Count,
            inactive.Count,
            inactive.Take(limit).ToList());
    }
}
