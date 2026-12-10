namespace Orders.Api;

/// <summary>
/// Prato do dia: dias da semana do produto ("0,3,6", 0 = domingo; vazio = todos os dias).
/// Mesma regra de Catalog.Api.Services.ProductDays e do cardápio (apps/storefront, productAvailableOn).
/// O dia vale no horário de São Paulo; encomenda usa o dia agendado.
/// </summary>
public static class ProductDays
{
    private static readonly string[] Names = ["domingo", "segunda", "terça", "quarta", "quinta", "sexta", "sábado"];

    /// <summary>Dias gravados; null quando vale todos os dias (vazio, inválido ou os 7 dias).</summary>
    public static IReadOnlySet<int>? Parse(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return null;
        var days = new HashSet<int>();
        foreach (var part in stored.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, out var day) || day is < 0 or > 6) return null;
            days.Add(day);
        }
        return days.Count is 0 or 7 ? null : days;
    }

    public static bool IsAvailableOn(string? stored, DayOfWeek day) =>
        Parse(stored) is not { } days || days.Contains((int)day);

    /// <summary>"quarta e sábado" / "segunda, quarta e sexta".</summary>
    public static string Describe(string? stored)
    {
        if (Parse(stored) is not { } days) return "todos os dias";
        var names = days.OrderBy(d => d).Select(d => Names[d]).ToList();
        return names.Count == 1 ? names[0] : $"{string.Join(", ", names[..^1])} e {names[^1]}";
    }

    /// <summary>
    /// Mensagem de recusa para o primeiro item fora do dia, ou null se todos podem ser pedidos.
    /// <paramref name="products"/>: (nome, dias gravados) de cada item do pedido.
    /// </summary>
    public static string? FirstUnavailable(IEnumerable<(string Name, string? Days)> products, DateTime serviceLocal, bool scheduled)
    {
        foreach (var (name, days) in products)
        {
            if (IsAvailableOn(days, serviceLocal.DayOfWeek)) continue;
            var when = scheduled ? "no dia escolhido" : "hoje";
            return $"\"{name}\" não é servido {when}: disponível só {Describe(days)}. Remova do carrinho para continuar.";
        }
        return null;
    }
}
