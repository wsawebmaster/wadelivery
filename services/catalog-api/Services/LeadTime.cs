namespace Catalog.Api.Models;

/// <summary>
/// Sob encomenda: prazo do produto e regras da loja (mesma regra do orders-api OrderScheduling e do cardápio).
/// </summary>
public static class LeadTime
{
    public const string Days = "days";
    public const string Hours = "hours";
    public const int MaxDays = 60;
    public const int MaxHours = 168;
    public const string DefaultCutoff = "18:00";
    public const int DefaultMaxAdvanceDays = 30;
    public const int MaxAdvanceDaysLimit = 180;
    /// <summary>Gravado quando o lojista escolhe "sem horário de corte" (null no banco = padrão 18:00).</summary>
    public const string NoCutoffStored = "-";

    public static string NormalizeUnit(string? unit) =>
        string.Equals(unit?.Trim(), Hours, StringComparison.OrdinalIgnoreCase) ? Hours : Days;

    /// <summary>Erro de validação do prazo do produto, ou null. 0 = volta a pronta entrega.</summary>
    public static string? ValidateProduct(int? value, string? unit)
    {
        if (value is null || value == 0) return null;
        if (unit is not null && !string.IsNullOrWhiteSpace(unit)
            && !string.Equals(unit.Trim(), Days, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(unit.Trim(), Hours, StringComparison.OrdinalIgnoreCase))
            return "Unidade do prazo inválida (dias ou horas).";
        var max = NormalizeUnit(unit) == Hours ? MaxHours : MaxDays;
        return value is < 1 || value > max
            ? (NormalizeUnit(unit) == Hours ? $"Prazo de preparo: 1 a {MaxHours} horas." : $"Prazo de preparo: 1 a {MaxDays} dias.")
            : null;
    }

    /// <summary>"18:00" válido; "" = sem corte.</summary>
    public static bool IsValidCutoff(string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return true;
        return TimeOnly.TryParseExact(v, "HH:mm", out _);
    }

    /// <summary>Valor público do corte: o padrão quando nulo, "" quando sem corte.</summary>
    public static string EffectiveCutoff(string? stored) =>
        stored is null ? DefaultCutoff : stored == NoCutoffStored ? "" : stored;

    /// <summary>Valor gravado a partir do pedido do painel ("" → sem corte).</summary>
    public static string StoredCutoff(string requested) =>
        requested.Trim().Length == 0 ? NoCutoffStored : requested.Trim();

    public static int EffectiveMaxAdvance(int? stored) =>
        stored is >= 1 and <= MaxAdvanceDaysLimit ? stored.Value : DefaultMaxAdvanceDays;
}
