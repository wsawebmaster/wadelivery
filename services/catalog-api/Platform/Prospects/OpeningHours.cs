using System.Globalization;
using System.Text.RegularExpressions;

namespace Catalog.Api.Platform.Prospects;

/// <summary>
/// Horário de funcionamento do lead (<c>prospects.OpeningHours</c>) num subconjunto do formato
/// <c>opening_hours</c> do OpenStreetMap: <c>Mo-Fr 11:00-15:00,18:00-23:00; Sa 18:00-23:00</c>,
/// <c>24/7</c>, dias sem horário (sem a regra) ou <c>off</c> = fechado; fim menor que o início
/// atravessa a meia-noite (<c>18:00-02:00</c>). Regra sem dias vale para todos; uma regra posterior
/// substitui as anteriores nos dias dela. Feriados, meses e semanas não são aceitos (o painel monta
/// o texto pela grade de dias; o que vier diferente do OSM vai para as observações).
/// Igual a <c>parseOpeningHours</c>/<c>formatOpeningHours</c> em <c>lib/prospeccao.ts</c>.
/// </summary>
public static partial class OpeningHours
{
    public const int MaxLength = 200;
    public const int MaxIntervalsPerDay = 3;

    /// <summary>Segunda (0) a domingo (6), como no OSM.</summary>
    public static readonly IReadOnlyList<string> Days = ["Mo", "Tu", "We", "Th", "Fr", "Sa", "Su"];

    /// <summary>Intervalo em minutos desde 00:00; <see cref="End"/> pode passar de 1440 (atravessa a meia-noite).</summary>
    public readonly record struct Interval(int Start, int End);

    [GeneratedRegex(@"^(\d{1,2}):(\d{2})-(\d{1,2}):(\d{2})$")]
    private static partial Regex TimeRange();

    /// <summary>Texto → semana (7 listas, segunda a domingo). Null quando não é um horário aceito.</summary>
    public static List<Interval>[]? Parse(string? value)
    {
        var text = (value ?? "").Trim();
        if (text.Length is 0 or > MaxLength) return null;
        var week = Enumerable.Range(0, 7).Select(_ => new List<Interval>()).ToArray();
        if (text == "24/7")
        {
            foreach (var day in week) day.Add(new Interval(0, 1440));
            return week;
        }
        var any = false;
        foreach (var raw in text.Split(';'))
        {
            var rule = raw.Trim();
            if (rule.Length == 0) continue;
            var space = rule.IndexOf(' ');
            string? daysPart;
            string timesPart;
            if (char.IsAsciiDigit(rule[0]))
            {
                daysPart = null;
                timesPart = rule;
            }
            else
            {
                if (space < 0) return null;
                daysPart = rule[..space];
                timesPart = rule[(space + 1)..].Trim();
            }
            var days = daysPart is null ? [0, 1, 2, 3, 4, 5, 6] : ParseDays(daysPart);
            if (days is null) return null;
            List<Interval> intervals = [];
            if (timesPart is not ("off" or "closed"))
            {
                foreach (var piece in timesPart.Split(','))
                {
                    var m = TimeRange().Match(piece.Trim());
                    if (!m.Success) return null;
                    var start = Minutes(m.Groups[1].Value, m.Groups[2].Value);
                    var end = Minutes(m.Groups[3].Value, m.Groups[4].Value);
                    if (start is null or 1440 || end is null || start == end) return null;
                    intervals.Add(new Interval(start.Value, end.Value < start.Value ? end.Value + 1440 : end.Value));
                }
                if (intervals.Count is 0 or > MaxIntervalsPerDay) return null;
                intervals.Sort((a, b) => a.Start.CompareTo(b.Start));
                for (var i = 1; i < intervals.Count; i++)
                    if (intervals[i].Start < intervals[i - 1].End) return null; // turnos sobrepostos
            }
            foreach (var d in days) week[d] = [.. intervals];
            any = true;
        }
        return any ? week : null;
    }

    /// <summary>"Mo-Fr", "Mo,We,Fr", "Sa-Mo" (volta a semana). Null quando inválido.</summary>
    private static List<int>? ParseDays(string value)
    {
        var result = new List<int>();
        foreach (var part in value.Split(','))
        {
            var range = part.Trim().Split('-');
            if (range.Length is 0 or > 2) return null;
            var from = DayIndex(range[0]);
            var to = range.Length == 2 ? DayIndex(range[1]) : from;
            if (from < 0 || to < 0) return null;
            for (var d = from; ; d = (d + 1) % 7)
            {
                if (!result.Contains(d)) result.Add(d);
                if (d == to) break;
            }
        }
        return result.Count == 0 ? null : result;
    }

    private static int DayIndex(string value)
    {
        for (var i = 0; i < Days.Count; i++)
            if (string.Equals(Days[i], value.Trim(), StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private static int? Minutes(string h, string m)
    {
        var hours = int.Parse(h, CultureInfo.InvariantCulture);
        var minutes = int.Parse(m, CultureInfo.InvariantCulture);
        if (minutes > 59 || hours > 24 || (hours == 24 && minutes > 0)) return null;
        return hours * 60 + minutes;
    }

    /// <summary>Semana → texto canônico (dias seguidos com o mesmo horário agrupados). Null quando tudo fechado.</summary>
    public static string? Format(List<Interval>[] week)
    {
        if (week.All(d => d.Count == 1 && d[0] is { Start: 0, End: 1440 })) return "24/7";
        var keys = week.Select(d => string.Join(",", d.Select(FormatInterval))).ToArray();
        var rules = new List<string>();
        var i = 0;
        while (i < 7)
        {
            if (keys[i].Length == 0) { i++; continue; }
            var j = i;
            while (j + 1 < 7 && keys[j + 1] == keys[i]) j++;
            rules.Add($"{(i == j ? Days[i] : $"{Days[i]}-{Days[j]}")} {keys[i]}");
            i = j + 1;
        }
        return rules.Count == 0 ? null : string.Join("; ", rules);
    }

    private static string FormatInterval(Interval it)
    {
        static string Hm(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";
        var end = it.End > 1440 ? it.End - 1440 : it.End;
        return $"{Hm(it.Start)}-{Hm(end)}";
    }

    /// <summary>Normaliza o texto; "" = limpar; null = inválido.</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var week = Parse(value);
        if (week is null) return null;
        return Format(week) ?? "";
    }
}
