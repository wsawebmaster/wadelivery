namespace Catalog.Api.Services;

/// <summary>
/// Prato do dia: dias da semana em que o produto aparece no cardápio e pode ser pedido.
/// Guardado como "0,3,6" (0 = domingo … 6 = sábado, igual a <see cref="DayOfWeek"/> e ao getDay() do navegador).
/// Nulo = todos os dias. O orders-api aplica a mesma regra (Orders.Api.ProductDays).
/// </summary>
public static class ProductDays
{
    private static readonly string[] Names = ["domingo", "segunda", "terça", "quarta", "quinta", "sexta", "sábado"];

    /// <summary>
    /// Normaliza o texto enviado pelo painel. "" ou os 7 dias = null (todos os dias).
    /// Valor fora do formato devolve erro.
    /// </summary>
    public static (string? Value, string? Error) Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (null, null);
        var days = new SortedSet<int>();
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, out var day) || day is < 0 or > 6)
                return (null, "Dias do produto inválidos (use 0 = domingo a 6 = sábado).");
            days.Add(day);
        }
        if (days.Count == 0 || days.Count == 7) return (null, null);
        return (string.Join(',', days), null);
    }

    /// <summary>Dias gravados (tolerante a dado antigo/inválido: nesse caso, todos os dias).</summary>
    public static IReadOnlySet<int>? Parse(string? stored)
    {
        var (value, error) = Normalize(stored);
        if (error is not null || value is null) return null;
        return value.Split(',').Select(int.Parse).ToHashSet();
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
}
