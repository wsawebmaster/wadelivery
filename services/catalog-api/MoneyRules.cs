namespace Catalog.Api;

/// <summary>
/// Valores em dinheiro digitados (preços, adicionais, taxas de entrega, mensalidade, pagamentos):
/// só múltiplos de R$ 0,50. Valores antigos fora da regra continuam valendo enquanto não forem
/// alterados (ex.: marcar indisponível um produto de R$ 22,90); o painel os arredonda ao editar.
/// </summary>
public static class MoneyRules
{
    public const decimal Step = 0.50m;

    public static string Message(string field) =>
        $"{field}: use valores múltiplos de R$ 0,50 (ex.: 10,00 ou 10,50).";

    public static bool IsHalfStep(decimal value) => value % Step == 0m;

    /// <summary>Válido quando é múltiplo de 0,50 ou é o mesmo valor já gravado (legado).</summary>
    public static bool IsAllowed(decimal? value, decimal? stored = null) =>
        value is null || IsHalfStep(value.Value) || (stored is not null && value.Value == stored.Value);

    /// <summary>Múltiplo de 0,50 mais próximo (22,90 → 23,00; 22,70 → 22,50).</summary>
    public static decimal Round(decimal value) =>
        Math.Round(value / Step, MidpointRounding.AwayFromZero) * Step;

    /// <summary>
    /// Preços do produto (único, média, inteira) e dos adicionais: cada valor novo ou alterado
    /// precisa ser múltiplo de 0,50; o que já estava gravado no produto continua aceito.
    /// </summary>
    public static string? CheckProduct(Models.UpsertProductRequest request, Models.ProductDto? existing)
    {
        if (!IsAllowed(request.Price, existing?.Price)) return Message("Preço");
        if (!IsAllowed(request.PriceMedia, existing?.PriceMedia)) return Message("Preço da média");
        if (!IsAllowed(request.PriceInteira, existing?.PriceInteira)) return Message("Preço da inteira");

        var storedOptions = (existing?.ModifierGroups ?? [])
            .SelectMany(g => g.Options ?? [])
            .Where(o => !string.IsNullOrWhiteSpace(o.Id))
            .GroupBy(o => o.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().PriceDelta, StringComparer.OrdinalIgnoreCase);
        foreach (var option in (request.ModifierGroups ?? []).SelectMany(g => g.Options ?? []))
        {
            decimal? stored = !string.IsNullOrWhiteSpace(option.Id) && storedOptions.TryGetValue(option.Id, out var s) ? s : null;
            if (!IsAllowed(option.PriceDelta, stored)) return Message($"Preço do adicional \"{option.Name}\"");
        }
        return null;
    }
}
