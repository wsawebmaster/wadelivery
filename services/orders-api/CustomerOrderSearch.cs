using Orders.Api.Data;
using Orders.Api.Models;

namespace Orders.Api;

/// <summary>
/// Busca dos últimos pedidos de um cliente (atendimento de Balcão/Telefone): o termo com
/// 4+ dígitos procura no telefone; caso contrário, no nome. Pedidos de mesa (sem telefone,
/// nome genérico) e cancelados ficam de fora.
/// </summary>
public static class CustomerOrderSearch
{
    public const int DefaultLimit = 8;
    public const int MaxLimit = 20;
    public const int MinPhoneDigits = 4;
    public const int MinNameLength = 2;

    public sealed record Criteria(string? PhoneDigits, string? NameLower);

    /// <summary>Interpreta o termo digitado. Retorna null quando é curto demais para buscar.</summary>
    public static Criteria? Parse(string? q)
    {
        var term = (q ?? "").Trim();
        if (term.Length == 0 || term.Length > 80) return null;

        var digits = OrderValidation.DigitsOnly(term);
        var hasLetters = term.Any(char.IsLetter);
        if (!hasLetters)
            return digits.Length >= MinPhoneDigits ? new Criteria(digits, null) : null;

        return term.Length >= MinNameLength ? new Criteria(null, term.ToLowerInvariant()) : null;
    }

    public static IQueryable<OrderEntity> Apply(IQueryable<OrderEntity> query, Criteria criteria)
    {
        query = query.Where(o => o.FulfillmentType != "dine_in" && o.Status != OrderStatus.Cancelled);
        if (criteria.PhoneDigits is { } digits)
            return query.Where(o => o.CustomerPhone.Contains(digits));
        var name = criteria.NameLower!;
        return query.Where(o => o.CustomerName.ToLower().Contains(name));
    }

    public static int ClampLimit(int? limit) => Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);
}
