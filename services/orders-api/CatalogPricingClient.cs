using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Orders.Api.Models;

namespace Orders.Api;

public class CatalogPricingClient
{
    private readonly HttpClient http;
    private readonly ILogger<CatalogPricingClient> logger;

    public CatalogPricingClient(
        HttpClient http,
        ILogger<CatalogPricingClient> logger,
        IHttpContextAccessor? httpContextAccessor = null)
    {
        this.http = http;
        this.logger = logger;

        var request = httpContextAccessor?.HttpContext?.Request;
        var slug = request?.Headers["X-Tenant-Slug"].FirstOrDefault()
            ?? request?.Query["tenant"].FirstOrDefault()
            ?? request?.Query["slug"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(slug))
            http.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Slug", slug);

        var authorization = request?.Headers.Authorization.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(authorization))
            http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", authorization);
    }

    /// <summary>Cardápio lido em PriceItemsAsync (o cliente é criado por requisição).</summary>
    private CatalogPayload? lastCatalog;

    public const string StoreUnavailableMessage = "Loja indisponível no momento. Não é possível fazer pedidos.";
    public const string DeliveryUnavailableMessage = "Não foi possível calcular a taxa de entrega agora. Tente novamente em instantes ou escolha retirar no local.";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<(List<OrderItemDto> PricedItems, decimal ItemsTotal, string? Error)> PriceItemsAsync(
        IEnumerable<OrderItemDto> requested,
        CancellationToken ct)
    {
        CatalogPayload? catalog;
        try
        {
            catalog = await http.GetFromJsonAsync<CatalogPayload>("api/v1/catalog", JsonOptions, ct);
            lastCatalog = catalog;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Forbidden)
        {
            // Loja bloqueada (inadimplência ou bloqueio manual): o catálogo responde 403.
            logger.LogInformation("Pedido recusado: loja inativa");
            return ([], 0, StoreUnavailableMessage);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Falha ao obter catálogo para precificar pedido");
            return ([], 0, "Não foi possível validar os preços do cardápio. Tente novamente.");
        }

        var byId = new Dictionary<string, ProductPayload>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, ProductPayload>(StringComparer.OrdinalIgnoreCase);
        // Produtos de categorias que permitem meio a meio (pizzaria).
        var halfHalfIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cat in catalog?.Categories ?? [])
        {
            foreach (var item in cat.Items ?? [])
            {
                if (!string.IsNullOrWhiteSpace(item.Id))
                {
                    byId[item.Id] = item;
                    if (cat.HalfHalf) halfHalfIds.Add(item.Id);
                }
                if (!string.IsNullOrWhiteSpace(item.Name))
                    byName[item.Name.Trim()] = item;
            }
        }

        // Pães da loja: opções aceitas no nome do item (o nome é remontado pelo cardápio).
        IReadOnlyList<string>? breadLabels = null;
        try
        {
            var store = await http.GetFromJsonAsync<StorePayload>("api/v1/store", JsonOptions, ct);
            breadLabels = store?.BreadOptions?.Select(b => b.Label ?? "").Where(l => l.Length > 0).ToList();
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Sem opções de pão da loja; usando as padrão");
        }

        var priced = new List<OrderItemDto>();
        decimal total = 0;
        foreach (var line in requested)
        {
            ProductPayload? product = null;
            if (!string.IsNullOrWhiteSpace(line.ProductId) && byId.TryGetValue(line.ProductId, out var byIdProduct))
                product = byIdProduct;
            else
            {
                var baseName = OrderValidation.BaseProductName(line.Name);
                if (byName.TryGetValue(baseName, out var byNameProduct))
                    product = byNameProduct;
            }

            if (product is null)
                return ([], 0, $"Produto não encontrado no cardápio: {OrderValidation.BaseProductName(line.Name)}");

            var unit = ResolveUnitPrice(product, line.Name);
            if (unit < 0) return ([], 0, "Preço inválido no cardápio.");

            // Meio a meio: os dois sabores precisam ser de categorias que permitem e diferentes;
            // vale o preço do sabor mais caro (no mesmo tamanho).
            ProductPayload? half = null;
            if (!string.IsNullOrWhiteSpace(line.HalfProductId))
            {
                if (!byId.TryGetValue(line.HalfProductId, out half))
                    return ([], 0, "Segundo sabor não encontrado no cardápio.");
                if (string.Equals(half.Id, product.Id, StringComparison.OrdinalIgnoreCase))
                    return ([], 0, "Escolha dois sabores diferentes para o meio a meio.");
                if (product.Id is null || !halfHalfIds.Contains(product.Id) || half.Id is null || !halfHalfIds.Contains(half.Id))
                    return ([], 0, $"'{product.Name}' e '{half.Name}' não podem ser pedidos meio a meio.");
                var halfUnit = ResolveUnitPrice(half, line.Name);
                if (halfUnit < 0) return ([], 0, "Preço inválido no cardápio.");
                unit = Math.Max(unit, halfUnit);
            }

            // Adicionais: parte do que o cliente enviou. Pedidos antigos (ou clientes em
            // cache anterior ao suporte a modifiers) podem ter o adicional gravado apenas
            // no texto do nome ("(Adic. Bacon +8,00)") — recupera pelo nome para não perder
            // o valor na re-precificação.
            var requestedModifiers = line.Modifiers;
            if (requestedModifiers is null || requestedModifiers.Count == 0)
            {
                requestedModifiers = RecoverModifiersFromName(product, line.Name);
                if (requestedModifiers.Count > 0)
                    logger.LogInformation(
                        "Adicionais recuperados do nome em '{Product}': {Count}",
                        OrderValidation.BaseProductName(line.Name), requestedModifiers.Count);
            }

            // Valida/calcula adições (grupos de modificadores) a partir do catálogo —
            // nunca confia no valor/preço enviado pelo cliente.
            var modifiers = new List<OrderItemModifierDto>();
            foreach (var mod in requestedModifiers)
            {
                if (string.IsNullOrWhiteSpace(mod.GroupId) || string.IsNullOrWhiteSpace(mod.OptionId))
                    return ([], 0, $"Adição inválida em '{OrderValidation.BaseProductName(line.Name)}'.");
                var group = product.ModifierGroups?.FirstOrDefault(g =>
                    string.Equals(g.Id, mod.GroupId, StringComparison.OrdinalIgnoreCase));
                if (group is null)
                    return ([], 0, $"Opção de adição não disponível para '{OrderValidation.BaseProductName(line.Name)}'.");
                var option = group.Options?.FirstOrDefault(o =>
                    string.Equals(o.Id, mod.OptionId, StringComparison.OrdinalIgnoreCase));
                if (option is null || option.Available == false)
                    return ([], 0, $"Opção '{mod.Name}' indisponível para '{OrderValidation.BaseProductName(line.Name)}'.");
                modifiers.Add(new OrderItemModifierDto(
                    group.Id, option.Id, option.Name ?? "", option.PriceDelta));
            }

            // Regra de escolha dos grupos (mín/máx de opções selecionadas).
            foreach (var group in product.ModifierGroups ?? [])
            {
                var selected = modifiers.Count(m => string.Equals(m.GroupId, group.Id, StringComparison.OrdinalIgnoreCase));
                // Grupo obrigatório sem mínimo informado vale como "escolha ao menos 1".
                var min = Math.Max(group.Required ? 1 : 0, group.Min);
                var max = group.Max <= 0 ? 10 : group.Max;
                if (selected < min)
                    return ([], 0, $"Selecione ao menos {min} opção(ões) em '{group.Name}'.");
                if (selected > max)
                    return ([], 0, $"Máximo de {max} opção(ões) em '{group.Name}'.");
            }

            var delta = modifiers.Sum(m => m.PriceDelta);
            unit += delta;
            var qty = line.Quantity;
            total += unit * qty;
            // Nome montado pelo cardápio (produto cobrado, tamanho, adicionais cobrados), não o
            // texto do navegador: a cozinha prepara exatamente o que foi pago.
            var itemName = OrderItemNameBuilder.Build(product, line.Name, modifiers, breadLabels,
                displayName: half is null ? null : OrderItemNameBuilder.HalfHalfName(product.Name, half.Name),
                comboSummary: OrderItemNameBuilder.ComboSummary(product.ComboItems, byId));
            priced.Add(new OrderItemDto(product.Id ?? line.ProductId, itemName, unit, qty,
                modifiers.Count == 0 ? null : modifiers, half?.Id));
        }

        return (priced, Math.Round(total, 2, MidpointRounding.AwayFromZero), null);
    }

    /// <summary>Prato do dia: (nome, dias) dos itens do pedido que têm dias definidos.</summary>
    /// <remarks>Chamar depois de PriceItemsAsync.</remarks>
    public List<(string Name, string? Days)> ProductDaysFor(IEnumerable<OrderItemDto> pricedItems)
    {
        // Usa o cardápio já lido em PriceItemsAsync (sem segunda chamada); sem ele, nada a conferir.
        var byId = (lastCatalog?.Categories ?? [])
            .SelectMany(c => c.Items ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p.Id))
            .GroupBy(p => p.Id!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var result = new List<(string, string?)>();
        foreach (var item in pricedItems)
        {
            if (item.ProductId is null || !byId.TryGetValue(item.ProductId, out var product)) continue;
            if (string.IsNullOrWhiteSpace(product.AvailableDays)) continue;
            result.Add((product.Name ?? item.Name, product.AvailableDays));
        }
        return result;
    }

    /// <summary>
    /// Encomendas: prazo dos produtos do pedido e regras da loja (horário, corte, antecedência). Sem produto
    /// sob encomenda não consulta a loja. Falha ao ler a loja → regras nulas (OrderScheduling recusa a encomenda).
    /// </summary>
    public async Task<(List<LeadTimeInfo> Leads, StoreSchedulingInfo? Store)> GetSchedulingAsync(
        IEnumerable<string?> productIds,
        CancellationToken ct)
    {
        var ids = new HashSet<string>(productIds.Where(id => !string.IsNullOrWhiteSpace(id))!, StringComparer.OrdinalIgnoreCase);
        var leads = new List<LeadTimeInfo>();
        try
        {
            // Reaproveita o cardápio já lido na precificação do mesmo pedido (sem segunda chamada).
            var catalog = lastCatalog ?? await http.GetFromJsonAsync<CatalogPayload>("api/v1/catalog", JsonOptions, ct);
            foreach (var item in (catalog?.Categories ?? []).SelectMany(c => c.Items ?? []))
            {
                if (item.Id is null || !ids.Contains(item.Id) || item.LeadTimeValue is not > 0) continue;
                leads.Add(new LeadTimeInfo(item.LeadTimeValue.Value, item.LeadTimeUnit ?? OrderScheduling.Days));
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Falha ao ler o prazo dos produtos (encomenda)");
            return ([], null);
        }
        if (leads.Count == 0) return (leads, null);

        try
        {
            var store = await http.GetFromJsonAsync<SchedulingStorePayload>("api/v1/store", JsonOptions, ct);
            if (store is null) return (leads, null);
            var perDay = store.Schedule?.PerDay is { Count: > 0 } days
                ? days.Select(d => new ScheduleDayInfo(d.Day, d.Enabled, d.Open ?? "", d.Close ?? "", d.BreakEnabled, d.BreakStart ?? "", d.BreakEnd ?? "")).ToList()
                : Enumerable.Range(0, 7).Select(d => new ScheduleDayInfo(d,
                    store.Schedule?.Days?.Contains(d) == true, store.Schedule?.Open ?? "", store.Schedule?.Close ?? "")).ToList();
            var cutoff = store.OrderCutoff ?? "18:00";
            var maxAdvance = store.MaxAdvanceDays is > 0 ? store.MaxAdvanceDays.Value : 30;
            return (leads, new StoreSchedulingInfo(perDay, cutoff, maxAdvance, store.AcceptScheduledOrders == true));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Falha ao ler o horário da loja (encomenda)");
            return (leads, null);
        }
    }

    private sealed class SchedulingStorePayload
    {
        public SchedulePayload? Schedule { get; set; }
        public string? OrderCutoff { get; set; }
        public int? MaxAdvanceDays { get; set; }
        /// <summary>true = encomendas aceitas; false ou nulo (catálogo antigo) = pausadas.</summary>
        public bool? AcceptScheduledOrders { get; set; }
    }

    private sealed class SchedulePayload
    {
        public int[]? Days { get; set; }
        public string? Open { get; set; }
        public string? Close { get; set; }
        public List<ScheduleDayPayload>? PerDay { get; set; }
    }

    private sealed class ScheduleDayPayload
    {
        public int Day { get; set; }
        public bool Enabled { get; set; }
        public string? Open { get; set; }
        public string? Close { get; set; }
        public bool BreakEnabled { get; set; }
        public string? BreakStart { get; set; }
        public string? BreakEnd { get; set; }
    }

    /// <summary>
    /// Preço unitário considerando o tamanho escolhido (Média/Inteira) nas porções.
    /// </summary>
    public static decimal ResolveUnitPrice(ProductPayload product, string lineName)
    {
        return OrderValidation.ExtractSizeOption(lineName) switch
        {
            "Média" when product.PriceMedia is > 0 => product.PriceMedia.Value,
            "Inteira" when product.PriceInteira is > 0 => product.PriceInteira.Value,
            _ => product.Price
        };
    }

    /// <summary>
    /// Reconstrói adicionais a partir do texto do nome da linha ("Adic. Bacon +8,00"),
    /// casando o nome da opção no catálogo (sem acentos/caixa). Melhor esforço: opções sem
    /// correspondência (removidas/renomeadas/indisponíveis) são ignoradas — o valor cobrado
    /// vem sempre do catálogo, nunca do texto.
    /// </summary>
    internal static List<OrderItemModifierDto> RecoverModifiersFromName(ProductPayload product, string? lineName)
    {
        var recovered = new List<OrderItemModifierDto>();
        if (product.ModifierGroups is null) return recovered;

        foreach (var addonName in OrderValidation.ExtractAddonNames(lineName))
        {
            var target = OrderValidation.NormalizeLabel(addonName);
            if (target.Length == 0) continue;

            ModifierGroupPayload? group = null;
            ModifierOptionPayload? option = null;
            foreach (var g in product.ModifierGroups)
            {
                var found = g.Options?.FirstOrDefault(o =>
                    !string.IsNullOrWhiteSpace(o.Name)
                    && string.Equals(OrderValidation.NormalizeLabel(o.Name), target, StringComparison.Ordinal));
                if (found is not null)
                {
                    group = g;
                    option = found;
                    break;
                }
            }

            if (group is null || option is null || option.Available == false) continue;
            if (string.IsNullOrWhiteSpace(group.Id) || string.IsNullOrWhiteSpace(option.Id)) continue;
            if (recovered.Any(m => string.Equals(m.OptionId, option.Id, StringComparison.OrdinalIgnoreCase))) continue;

            recovered.Add(new OrderItemModifierDto(group.Id, option.Id, option.Name ?? addonName, option.PriceDelta));
        }

        return recovered;
    }

    public static bool IsPickup(CreateOrderRequest body) =>
        string.Equals((body.FulfillmentType ?? "").Trim(), "pickup", StringComparison.OrdinalIgnoreCase);

    public static bool IsDineIn(CreateOrderRequest body) =>
        string.Equals((body.FulfillmentType ?? "").Trim(), "dine_in", StringComparison.OrdinalIgnoreCase);

    public async Task<(decimal Fee, string? Error)> QuoteDeliveryAsync(
        CreateOrderRequest body,
        CancellationToken ct)
    {
        if (IsPickup(body) || IsDineIn(body))
            return (0, null);

        try
        {
            var store = await http.GetFromJsonAsync<StorePayload>("api/v1/store", JsonOptions, ct);
            if (store is null)
                return (0, "Loja indisponível para calcular entrega.");

            // Por km (taxa/km > 0) ou taxa fixa (taxa/km 0 + taxa mínima > 0): ambos usam a
            // cotação por distância, que aplica o raio máximo.
            var usesKm = store.Latitude is not null
                && store.Longitude is not null
                && (store.DeliveryFeePerKm > 0 || store.MinDeliveryFee > 0);

            // A taxa é sempre calculada aqui, nunca vinda do navegador: sem isso, quem alterasse a
            // requisição pagaria só a taxa mínima e pediria para fora da área de entrega.
            if (usesKm)
            {
                var (street, numberFromAddress) = SplitStreetAndNumber(body.Address);
                var number = FirstNonEmpty(body.Number, numberFromAddress);
                // Só o endereço (como a cotação do cardápio): coordenadas enviadas pelo cliente são
                // ignoradas, senão bastaria mandar um ponto ao lado da loja para pagar menos.
                var quoteReq = new
                {
                    cep = body.Cep,
                    address = street,
                    number,
                    neighborhood = body.Neighborhood,
                    city = body.City,
                    state = body.State
                };

                using var res = await http.PostAsJsonAsync("api/v1/delivery/quote", quoteReq, ct);
                if (res.IsSuccessStatusCode)
                {
                    var quote = await res.Content.ReadFromJsonAsync<QuotePayload>(JsonOptions, ct);
                    if (quote is not null)
                    {
                        if (quote.Ok && quote.WithinRange)
                            return (DeliveryFeeRounding.RoundUpToHalfReal(Math.Max(0, quote.Fee)), null);

                        // Fora do raio ou endereço não localizado: o pedido de entrega é recusado.
                        logger.LogInformation("Entrega recusada pela cotação: {Error}", quote.Error);
                        return (0, quote.Error ?? "Não localizamos este endereço. Confira o CEP, a rua e o número.");
                    }
                }
                else
                {
                    logger.LogWarning("delivery/quote HTTP {Status}", (int)res.StatusCode);
                }

                return (0, DeliveryUnavailableMessage);
            }

            // Taxa por bairro (quando km não está configurado)
            var neighborhood = string.IsNullOrWhiteSpace(body.Neighborhood)
                ? OrderMapping.InferNeighborhood(body.Address)
                : body.Neighborhood.Trim();

            if (!string.IsNullOrWhiteSpace(neighborhood)
                && store.DeliveryFees is not null
                && TryGetNeighborhoodFee(store.DeliveryFees, neighborhood, out var fee))
            {
                return (ApplyMinFee(Math.Max(0, fee), store.MinDeliveryFee), null);
            }

            // Loja sem tabela de bairros e sem entrega por km: vale a taxa configurada pela loja.
            if ((store.DeliveryFees is null || store.DeliveryFees.Count == 0) && store.MinDeliveryFee > 0)
                return (DeliveryFeeRounding.RoundUpToHalfReal(store.MinDeliveryFee), null);

            return (0, "Este bairro não está na área de entrega configurada.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Falha ao cotar entrega");
            return (0, DeliveryUnavailableMessage);
        }
    }

    /// <summary>
    /// Consulta o status de aceite da loja (expediente/intervalo) para bloquear pedidos fora do
    /// horário. Retorna null quando o catálogo está inacessível — nesse caso o chamador faz
    /// fail-open (aceita o pedido) para não derrubar pedidos por falha de infra.
    /// </summary>
    public async Task<(bool Accepting, string? Message)?> GetStoreStatusAsync(CancellationToken ct)
    {
        try
        {
            var status = await http.GetFromJsonAsync<StoreStatusPayload>("api/v1/store/status", JsonOptions, ct);
            return status is null
                ? (true, null)
                : (status.Accepting, status.Message);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Falha ao consultar status da loja; prosseguindo (fail-open)");
            return null;
        }
    }

    /// <summary>
    /// Consulta a configuração de avanço automático ("Confirmado → Em preparação") da loja.
    /// Em falha de infra retorna Desabilitado (fail-closed) para nunca avançar pedidos indevidamente.
    /// </summary>
    public async Task<(bool Enabled, int Minutes)> GetAutoAdvanceConfigAsync(CancellationToken ct)
    {
        try
        {
            var store = await http.GetFromJsonAsync<AutoAdvancePayload>("api/v1/store", JsonOptions, ct);
            if (store is null || !store.AutoAdvancePreparing)
                return (false, 0);

            var minutes = store.AutoAdvancePreparingMinutes > 0 ? store.AutoAdvancePreparingMinutes : 5;
            return (true, minutes);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Falha ao consultar config de avanço automático; desabilitando (fail-closed)");
            return (false, 0);
        }
    }

    private static decimal ApplyMinFee(decimal fee, decimal minFee)
    {
        var value = minFee > 0 && fee < minFee ? minFee : fee;
        return DeliveryFeeRounding.RoundUpToHalfReal(value);
    }

    private static bool TryGetNeighborhoodFee(
        Dictionary<string, decimal> fees,
        string neighborhood,
        out decimal fee)
    {
        if (fees.TryGetValue(neighborhood, out fee))
            return true;

        var match = fees.FirstOrDefault(kv =>
            string.Equals(kv.Key.Trim(), neighborhood.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(match.Key))
        {
            fee = match.Value;
            return true;
        }

        fee = 0;
        return false;
    }

    /// <summary>
    /// Endereço do storefront: "Rua X, 123, Bairro, Cidade - UF"
    /// </summary>
    private static (string Street, string? Number) SplitStreetAndNumber(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return ("", null);

        var parts = address.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return ("", null);

        var street = parts[0];
        string? number = null;
        if (parts.Length >= 2 && Regex.IsMatch(parts[1], @"^\d+[A-Za-z]?$"))
            number = parts[1];

        return (street, number);
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v))
                return v.Trim();
        }
        return null;
    }

    private sealed class CatalogPayload
    {
        public List<CategoryPayload>? Categories { get; set; }
    }

    private sealed class CategoryPayload
    {
        public bool HalfHalf { get; set; }
        public List<ProductPayload>? Items { get; set; }
    }

    public sealed class ProductPayload
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public decimal Price { get; set; }
        public decimal? PriceMedia { get; set; }
        public decimal? PriceInteira { get; set; }
        public List<ModifierGroupPayload>? ModifierGroups { get; set; }
        /// <summary>Combo: itens incluídos (só para o nome do item; o preço é Price).</summary>
        public List<ComboItemPayload>? ComboItems { get; set; }
        /// <summary>Sob encomenda: prazo mínimo de preparo (null = pronta entrega).</summary>
        public int? LeadTimeValue { get; set; }
        public string? LeadTimeUnit { get; set; }
        /// <summary>Prato do dia: "0,3,6" (0 = domingo); null = todos os dias.</summary>
        public string? AvailableDays { get; set; }
    }

    public sealed class ComboItemPayload
    {
        public string? ProductId { get; set; }
        public int Quantity { get; set; } = 1;
    }

    /// <summary>
    /// Payload de grupo de modificadores vindo do catálogo público. Apenas o que a
    /// precificação precisa: ids, nomes, regras de escolha e preço das opções.
    /// </summary>
    public sealed class ModifierGroupPayload
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public bool Required { get; set; }
        public int Min { get; set; }
        public int Max { get; set; }
        public List<ModifierOptionPayload>? Options { get; set; }
    }

    public sealed class ModifierOptionPayload
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public decimal PriceDelta { get; set; }
        public bool Available { get; set; } = true;
    }

    private sealed class StorePayload
    {
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
        public decimal DeliveryFeePerKm { get; set; }
        public decimal MinDeliveryFee { get; set; }
        public Dictionary<string, decimal>? DeliveryFees { get; set; }
        public List<BreadOptionPayload>? BreadOptions { get; set; }
    }

    private sealed class BreadOptionPayload
    {
        public string? Label { get; set; }
    }

    private sealed class StoreStatusPayload
    {
        public bool AcceptingOrders { get; set; }
        public bool Open { get; set; }
        public bool OnBreak { get; set; }
        public bool Accepting { get; set; }
        public string? Message { get; set; }
    }

    private sealed class AutoAdvancePayload
    {
        public bool AutoAdvancePreparing { get; set; }
        public int AutoAdvancePreparingMinutes { get; set; }
    }

    /// <summary>
    /// Consulta as feature flags de consumo no local da loja.
    /// Em falha de infra retorna tudo desabilitado (fail-closed) — nunca ativa
    /// um recurso novo por erro de infraestrutura.
    /// </summary>
    public async Task<(bool DineInEnabled, bool CustomerQrOrdersEnabled, bool WaiterOrdersEnabled, bool AllowManualTableEntry, bool RequireCustomerNameForQrOrder, bool AllowCustomerChooseWaiter)> GetDineInConfigAsync(CancellationToken ct)
    {
        try
        {
            var store = await http.GetFromJsonAsync<DineInPayload>("api/v1/store", JsonOptions, ct);
            if (store is null)
                return (false, false, false, false, false, false);
            return (
                store.DineInEnabled,
                store.CustomerQrOrdersEnabled,
                store.WaiterOrdersEnabled,
                store.AllowManualTableEntry,
                store.RequireCustomerNameForQrOrder,
                store.AllowCustomerChooseWaiter);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Falha ao consultar config de dine-in; desabilitando (fail-closed)");
            return (false, false, false, false, false, false);
        }
    }

    private sealed class DineInPayload
    {
        public bool DineInEnabled { get; set; }
        public bool CustomerQrOrdersEnabled { get; set; }
        public bool WaiterOrdersEnabled { get; set; }
        public bool AllowManualTableEntry { get; set; }
        public bool RequireCustomerNameForQrOrder { get; set; }
        public bool AllowCustomerChooseWaiter { get; set; }
    }

    private sealed class QuotePayload
    {
        public bool Ok { get; set; }
        public bool WithinRange { get; set; }
        public decimal Fee { get; set; }
        public string? Error { get; set; }
    }
}
