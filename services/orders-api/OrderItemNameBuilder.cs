using System.Globalization;
using System.Text.RegularExpressions;

namespace Orders.Api;

/// <summary>
/// Nome do item que aparece no painel e no cupom da cozinha, montado a partir do cardápio — não do
/// texto enviado pelo navegador. Sem isso, dava para cobrar um produto barato (pelo id) com o nome
/// de um caro, ou escrever adicionais no nome sem pagar por eles.
///
/// Formato (o mesmo do cardápio): <c>Produto (opção) (Sem X; Adic. Bacon +8,00; Opção grátis) (Obs.: …)</c>
/// - produto: nome do cadastro;
/// - opção: só tamanhos que o produto tem (Média/Inteira) e opções conhecidas (pão, estilo);
/// - adicionais: exatamente os cobrados, com o preço do cardápio;
/// - "Sem X" e a observação do cliente são mantidos (não alteram o valor).
/// </summary>
public static partial class OrderItemNameBuilder
{
    public const int MaxRemovalLength = 60;
    public const int MaxComboSummaryLength = 100;

    /// <summary>Opções que o cardápio pode pôr no nome, além dos pães da loja.</summary>
    public static readonly string[] FixedOptionLabels = ["Normal", "Prensado", "Média", "Inteira"];

    /// <summary>Pães padrão do cardápio quando a loja não cadastrou os seus.</summary>
    public static readonly string[] DefaultBreadLabels = ["Pão francês", "Pão hambúrguer"];

    public static string Build(
        CatalogPricingClient.ProductPayload product,
        string? requestedName,
        IReadOnlyList<Models.OrderItemModifierDto> charged,
        IEnumerable<string>? breadLabels,
        string? displayName = null,
        string? comboSummary = null)
    {
        var original = (requestedName ?? "").Trim();
        var baseName = !string.IsNullOrWhiteSpace(displayName) ? displayName.Trim()
            : string.IsNullOrWhiteSpace(product.Name) ? OrderValidation.BaseProductName(original) : product.Name.Trim();

        // Observação do cliente (texto livre, já é exibida como observação).
        var obs = "";
        var obsIdx = original.IndexOf(" (Obs.:", StringComparison.OrdinalIgnoreCase);
        var head = original;
        if (obsIdx > 0)
        {
            obs = original[obsIdx..].Trim();
            head = original[..obsIdx];
        }

        var allowedOptions = FixedOptionLabels
            .Concat(breadLabels is null || !breadLabels.Any() ? DefaultBreadLabels : breadLabels)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .GroupBy(OrderValidation.NormalizeLabel)
            .ToDictionary(g => g.Key, g => g.First().Trim());

        var options = new List<string>();
        var removals = new List<string>();
        foreach (var chunk in ChunkRegex().Matches(head).Select(m => m.Groups[1].Value))
        {
            foreach (var raw in chunk.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (raw.StartsWith("Sem ", StringComparison.OrdinalIgnoreCase))
                {
                    var removal = raw[4..].Trim();
                    if (removal.Length > MaxRemovalLength) removal = removal[..MaxRemovalLength].Trim();
                    if (removal.Length > 0 && !removals.Contains(removal, StringComparer.OrdinalIgnoreCase))
                        removals.Add(removal);
                    continue;
                }
                // Adicionais e textos soltos não entram: os adicionais vêm do que foi cobrado.
                if (!allowedOptions.TryGetValue(OrderValidation.NormalizeLabel(raw), out var option)) continue;
                if (option == "Média" && product.PriceMedia is not > 0) continue;
                if (option == "Inteira" && product.PriceInteira is not > 0) continue;
                if (!options.Contains(option)) options.Add(option);
            }
        }

        var custom = removals.Select(r => $"Sem {r}")
            .Concat(charged.Select(m => m.PriceDelta > 0
                ? $"Adic. {m.Name} +{m.PriceDelta.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',')}"
                : m.Name))
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();

        var name = baseName;
        foreach (var option in options) name += $" ({option})";
        if (!string.IsNullOrWhiteSpace(comboSummary)) name += $" (Combo: {comboSummary})";
        if (custom.Count > 0) name += $" ({string.Join("; ", custom)})";
        if (obs.Length > 0) name += $" {obs}";
        return name;
    }

    /// <summary>"Meio a meio: Calabresa / Mussarela".</summary>
    public static string HalfHalfName(string? first, string? second) =>
        $"Meio a meio: {(first ?? "").Trim()} / {(second ?? "").Trim()}";

    /// <summary>Itens do combo pelo cardápio ("1x X-Burger + 1x Batata"); itens fora do cardápio são omitidos.</summary>
    public static string? ComboSummary(
        IEnumerable<CatalogPricingClient.ComboItemPayload>? items,
        IReadOnlyDictionary<string, CatalogPricingClient.ProductPayload> byId)
    {
        if (items is null) return null;
        var parts = items
            .Where(i => !string.IsNullOrWhiteSpace(i.ProductId) && byId.ContainsKey(i.ProductId!))
            .Select(i => $"{Math.Clamp(i.Quantity, 1, 10)}x {byId[i.ProductId!].Name?.Trim()}")
            .ToList();
        if (parts.Count == 0) return null;
        var text = string.Join(" + ", parts);
        // O nome inteiro precisa caber nos 200 caracteres aceitos ao alterar os itens do pedido.
        return text.Length <= MaxComboSummaryLength ? text : text[..(MaxComboSummaryLength - 1)].TrimEnd() + "…";
    }

    [GeneratedRegex(@"\(([^()]*)\)")]
    private static partial Regex ChunkRegex();
}
