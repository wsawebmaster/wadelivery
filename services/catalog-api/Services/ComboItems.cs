using System.Text.Json;
using Catalog.Api.Models;

namespace Catalog.Api.Services;

/// <summary>Itens de combo: normaliza (junta repetidos, limita quantidade) e (de)serializa o JSON do produto.</summary>
public static class ComboItems
{
    public const int MaxItems = 10;
    public const int MaxQuantity = 10;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Lista limpa: ids válidos, sem o próprio produto, repetidos somados; null quando vazia.</summary>
    public static List<ComboItemDto>? Normalize(IEnumerable<ComboItemDto>? items, string? selfId = null)
    {
        if (items is null) return null;
        var merged = items
            .Where(i => !string.IsNullOrWhiteSpace(i.ProductId))
            .Select(i => new ComboItemDto(i.ProductId.Trim(), Math.Clamp(i.Quantity, 1, MaxQuantity)))
            .Where(i => !string.Equals(i.ProductId, selfId, StringComparison.OrdinalIgnoreCase))
            .GroupBy(i => i.ProductId, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ComboItemDto(g.Key, Math.Min(MaxQuantity, g.Sum(i => i.Quantity))))
            .Take(MaxItems)
            .ToList();
        return merged.Count == 0 ? null : merged;
    }

    public static string? Validate(IEnumerable<ComboItemDto>? items)
    {
        if (items is null) return null;
        var list = items.ToList();
        if (list.Count > MaxItems) return $"Um combo pode ter no máximo {MaxItems} itens.";
        foreach (var i in list)
        {
            if (string.IsNullOrWhiteSpace(i.ProductId) || !CatalogInputValidation.IsSafeId(i.ProductId))
                return "Item do combo inválido.";
            if (i.Quantity is < 1 or > MaxQuantity) return $"Quantidade de cada item do combo: 1 a {MaxQuantity}.";
        }
        return null;
    }

    public static string? Serialize(IEnumerable<ComboItemDto>? items, string? selfId = null) =>
        Normalize(items, selfId) is { } list ? JsonSerializer.Serialize(list, Json) : null;

    public static List<ComboItemDto>? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return Normalize(JsonSerializer.Deserialize<List<ComboItemDto>>(json, Json)); }
        catch (JsonException) { return null; }
    }
}
