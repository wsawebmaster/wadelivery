using System.Globalization;

namespace Orders.Api;

/// <summary>Prazo de um produto sob encomenda ("days" conta com o horário de corte; "hours" é a partir de agora).</summary>
public sealed record LeadTimeInfo(int Value, string Unit);

/// <summary>Um dia da semana (0 = domingo) do horário da loja, como em ScheduleDayDto do catalog-api.</summary>
public sealed record ScheduleDayInfo(int Day, bool Enabled, string Open, string Close, bool BreakEnabled = false, string BreakStart = "", string BreakEnd = "");

/// <summary>Regras de encomenda da loja: horário por dia, corte ("" = sem corte) e antecedência máxima.</summary>
public sealed record StoreSchedulingInfo(IReadOnlyList<ScheduleDayInfo> PerDay, string Cutoff, int MaxAdvanceDays, bool Accepting = false);

/// <summary>
/// Encomendas: data mínima pelo prazo dos itens e validação da data escolhida pelo cliente (horário de
/// São Paulo). Mesma regra do cardápio (apps/storefront, earliestOrderSlot/validateScheduledSlot).
/// </summary>
public static class OrderScheduling
{
    public const string Days = "days";
    public const string Hours = "hours";
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static TimeZoneInfo SaoPaulo { get; } = ResolveSaoPaulo();

    public static DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), SaoPaulo);

    public static DateTime ToUtc(DateTime local) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), SaoPaulo);

    /// <summary>
    /// Primeiro instante (local) aceito para o carrinho. Em dias: a partir de 00:00 do dia (hoje antes do
    /// corte, senão amanhã) + N dias. Em horas: agora + N horas. Vale o maior prazo entre os itens.
    /// </summary>
    public static DateTime EarliestLocal(IEnumerable<LeadTimeInfo> leads, string cutoff, DateTime nowLocal)
    {
        var earliest = nowLocal;
        foreach (var lead in leads)
        {
            if (lead.Value <= 0) continue;
            DateTime candidate;
            if (string.Equals(lead.Unit, Hours, StringComparison.OrdinalIgnoreCase))
            {
                candidate = nowLocal.AddHours(lead.Value);
            }
            else
            {
                var baseDay = nowLocal.Date;
                if (TryParseTime(cutoff, out var cut) && nowLocal.TimeOfDay >= cut) baseDay = baseDay.AddDays(1);
                candidate = baseDay.AddDays(lead.Value);
            }
            if (candidate > earliest) earliest = candidate;
        }
        return earliest;
    }

    /// <summary>
    /// Data da encomenda para gravar (UTC) ou o erro para o cliente. Sem item sob encomenda a data é ignorada
    /// (null, null). Com item sob encomenda a data é obrigatória e precisa respeitar prazo, antecedência máxima
    /// e o horário de funcionamento daquele dia.
    /// </summary>
    public static (DateTime? ScheduledForUtc, string? Error) Resolve(
        string? requested,
        IReadOnlyList<LeadTimeInfo> leads,
        StoreSchedulingInfo? store,
        DateTime utcNow)
    {
        if (leads.Count == 0 || leads.All(l => l.Value <= 0)) return (null, null);
        if (store is null) return (null, "Não foi possível conferir a data da encomenda agora. Tente novamente.");
        if (!store.Accepting)
            return (null, "A loja não está aceitando encomendas no momento. Remova os produtos sob encomenda para continuar.");
        if (string.IsNullOrWhiteSpace(requested))
            return (null, "Este pedido tem produto sob encomenda: escolha a data e o horário para receber.");
        if (!TryParseLocal(requested, out var chosen))
            return (null, "Data da encomenda inválida.");

        var nowLocal = ToLocal(utcNow);
        var earliest = EarliestLocal(leads, store.Cutoff, nowLocal);
        if (chosen <= nowLocal || chosen < earliest)
            return (null, $"A data mais próxima para este pedido é {FormatDay(earliest)}. Escolha outra data.");
        var maxDays = Math.Max(1, store.MaxAdvanceDays);
        if (chosen.Date > nowLocal.Date.AddDays(maxDays))
            return (null, $"A loja aceita encomendas com até {maxDays} dias de antecedência.");
        if (!IsOpenAt(store.PerDay, chosen))
            return (null, $"A loja não funciona em {FormatDay(chosen)} às {chosen:HH\\:mm}. Escolha outro horário.");
        return (ToUtc(chosen), null);
    }

    /// <summary>Loja aberta nesse instante local (dia ativo, dentro do horário e fora da pausa).</summary>
    public static bool IsOpenAt(IReadOnlyList<ScheduleDayInfo> perDay, DateTime local)
    {
        var day = perDay.FirstOrDefault(d => d.Day == (int)local.DayOfWeek);
        if (day is null || !day.Enabled) return false;
        if (!TryParseTime(day.Open, out var open) || !TryParseTime(day.Close, out var close)) return false;
        var t = local.TimeOfDay;
        // Fechamento depois da meia-noite (ex.: 18:00–02:00): o trecho da madrugada fica para o dia seguinte.
        var inside = close > open ? t >= open && t < close : t >= open;
        if (!inside) return false;
        if (day.BreakEnabled && TryParseTime(day.BreakStart, out var bs) && TryParseTime(day.BreakEnd, out var be) && be > bs)
            if (t >= bs && t < be) return false;
        return true;
    }

    /// <summary>"sex, 05/12".</summary>
    public static string FormatDay(DateTime local) =>
        local.ToString("ddd, dd/MM", PtBr).Replace(".", "");

    /// <summary>ISO com fuso (convertido para São Paulo) ou sem fuso (já em horário de São Paulo).</summary>
    public static bool TryParseLocal(string value, out DateTime local)
    {
        local = default;
        var text = value.Trim();
        if (text.Length > 40) return false;
        var hasOffset = text.EndsWith('Z') || System.Text.RegularExpressions.Regex.IsMatch(text, @"[+-]\d{2}:?\d{2}$");
        if (hasOffset)
        {
            if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto)) return false;
            local = ToLocal(dto.UtcDateTime);
            return true;
        }
        if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var plain)) return false;
        local = DateTime.SpecifyKind(plain, DateTimeKind.Unspecified);
        return true;
    }

    public static bool TryParseTime(string? value, out TimeSpan time)
    {
        time = default;
        var v = (value ?? "").Trim();
        if (v.Length == 0) return false;
        if (!TimeOnly.TryParseExact(v, ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return false;
        time = t.ToTimeSpan();
        return true;
    }

    private static TimeZoneInfo ResolveSaoPaulo()
    {
        foreach (var id in new[] { "America/Sao_Paulo", "E. South America Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (TimeZoneNotFoundException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("BRT", TimeSpan.FromHours(-3), "BRT", "BRT");
    }
}
