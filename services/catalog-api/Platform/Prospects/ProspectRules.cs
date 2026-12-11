namespace Catalog.Api.Platform.Prospects;

/// <summary>
/// Regras puras da prospecção: pontuação (quem tem mais chance de virar cliente), WhatsApp,
/// cadência de contatos e situações. Sem banco nem HTTP, para testar isoladamente.
/// </summary>
public static class ProspectRules
{
    public const string New = "novo";
    public const string Contacted = "contatado";
    public const string Replied = "respondeu";
    /// <summary>Chamada de implantação (15 min) marcada; NextActionAt = dia da chamada.</summary>
    public const string Scheduled = "agendado";
    public const string Trial = "teste";
    public const string Active = "ativo";
    public const string Lost = "perdido";
    /// <summary>Já usa outro sistema: sai da cadência e do quadro principal; volta na data de retomada (NextActionAt).</summary>
    public const string OtherSystem = "outro_sistema";
    /// <summary>Motivo de perda que, em vez de "perdido", leva para <see cref="OtherSystem"/>.</summary>
    public const string LostReasonOtherSystem = "Já usa outro sistema";
    public const string DoNotContact = "nao_contatar";

    public static readonly IReadOnlyList<string> Statuses = [New, Contacted, Replied, Scheduled, Trial, Active, OtherSystem, Lost, DoNotContact];

    /// <summary>Segmentos com mais pedidos de delivery e mais dor com comissão de app.</summary>
    public static readonly IReadOnlyList<string> PrioritySegments = ["hamburgueria", "pizzaria", "marmitaria", "acai", "lanchonete"];

    /// <summary>
    /// Cadência: depois do toque N, o próximo vem em N dias (D0 → D2 → D5 → D10). Depois do 4º toque,
    /// a próxima ação (D13) é decidir: sem resposta → perdido, com retomada em alguns meses.
    /// </summary>
    private static readonly int[] DaysUntilNextTouch = [2, 3, 5, 3];

    public const int MaxTouches = 4;

    /// <summary>Tipos de registro no histórico do lead (prospect_history.Kind).</summary>
    public const string HistoryCreated = "criado";
    public const string HistoryContact = "contato";
    public const string HistoryPast = "anterior";
    public const string HistoryStatus = "situacao";
    public const string HistoryNote = "nota";

    public static bool IsValidStatus(string? status) => status is not null && Statuses.Contains(status);

    /// <summary>Onde o lead foi encontrado (busca = aba "Buscar lojas"; os demais, achados à mão).</summary>
    public static readonly IReadOnlyList<string> FoundViaOptions = ["busca", "instagram", "google_maps", "app_delivery", "indicacao", "presencial", "outro"];

    /// <summary>Abordagem da mensagem: ganho de tempo ou economia (comissão).</summary>
    public static readonly IReadOnlyList<string> MessageAngles = ["tempo", "economia"];

    /// <summary>Canal de um contato feito.</summary>
    public static readonly IReadOnlyList<string> Channels = ["whatsapp", "instagram", "ligacao", "presencial", "email"];

    /// <summary>"Instagram " → "instagram"; vazio → "" (limpar); fora da lista → null (inválido).</summary>
    public static string? CleanOption(string? value, IReadOnlyList<string> options)
    {
        var v = (value ?? "").Trim().ToLowerInvariant();
        return v.Length == 0 ? "" : options.Contains(v) ? v : null;
    }

    /// <summary>
    /// Contato(s) feito(s) antes de o lead entrar na lista (achado e abordado por conta própria):
    /// "novo" vira "contatado" e, na cadência, o próximo toque conta a partir do último contato
    /// (pode já estar vencido). Situações adiante (respondeu, teste…) ficam como estão.
    /// </summary>
    /// <param name="currentNext">Próxima ação atual do lead.</param>
    /// <param name="keepCurrent">true quando o Dev escolheu a próxima ação no mesmo pedido.</param>
    public static TouchOutcome PastContact(string status, int touches, DateTime lastContactAt, DateTime? currentNext, bool keepCurrent)
    {
        var count = Math.Clamp(touches, 1, MaxTouches);
        return status switch
        {
            New or Contacted => new TouchOutcome(Contacted, count, keepCurrent ? currentNext : NextTouchAfter(count, lastContactAt)),
            _ => new TouchOutcome(status, count, currentNext),
        };
    }

    /// <summary>Respostas de "Já possui cardápio digital?" ("" ou null = não sei).</summary>
    public static readonly IReadOnlyList<string> DigitalMenuAnswers = ["sim", "nao"];

    /// <summary>Nome do sistema: texto curto, sem quebras de linha nem caracteres de controle; vazio → null.</summary>
    public static string? CleanDigitalMenuName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = new string(value.Trim().Where(c => !char.IsControl(c)).ToArray());
        while (text.Contains("  ", StringComparison.Ordinal)) text = text.Replace("  ", " ", StringComparison.Ordinal);
        return text.Length == 0 ? null : text.Length <= 60 ? text : text[..60];
    }

    /// <summary>
    /// Celular brasileiro (DDD + 9 dígitos começando com 9) → "55" + dígitos. Fixo, vazio ou inválido → null
    /// (fixo raramente tem WhatsApp; o Dev pode informar o número à mão).
    /// </summary>
    public static string? NormalizeWhatsApp(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var digits = new string(phone.Where(char.IsAsciiDigit).ToArray());
        if (digits.StartsWith("55", StringComparison.Ordinal) && digits.Length is 12 or 13) digits = digits[2..];
        digits = digits.TrimStart('0');
        if (digits.Length != 11 || digits[2] != '9' || digits[0] == '0' || digits[1] == '0') return null;
        return "55" + digits;
    }

    /// <summary>Site que não é próprio (app de delivery, rede social, agregador de links).</summary>
    public static bool IsThirdPartySite(string? website)
    {
        if (string.IsNullOrWhiteSpace(website)) return false;
        var w = website.ToLowerInvariant();
        string[] thirdParty = ["ifood.", "instagram.", "facebook.", "linktr.ee", "wa.me", "whatsapp.", "anota.ai", "goomer.", "aiqfome.", "rappi.", "bio.link", "beacons.ai"];
        return thirdParty.Any(w.Contains);
    }

    /// <summary>
    /// Pontuação de 0 a 100: segmento prioritário, volume de avaliações (proxy de movimento), nota,
    /// celular (dá para chamar no WhatsApp) e falta de site próprio (ainda não tem canal direto).
    /// </summary>
    public static int Score(string? segment, double? rating, int? ratingCount, string? phone, string? website)
    {
        var score = 0;
        if (segment is not null && PrioritySegments.Contains(segment)) score += 20;
        else if (!string.IsNullOrWhiteSpace(segment)) score += 10;

        score += ratingCount switch
        {
            >= 50 and <= 500 => 25,
            >= 20 and < 50 => 12,
            > 500 and <= 1500 => 12,
            > 1500 => 5,
            _ => 0,
        };
        score += rating switch
        {
            >= 4.2 => 15,
            >= 3.8 => 8,
            _ => 0,
        };
        if (NormalizeWhatsApp(phone) is not null) score += 25;
        if (string.IsNullOrWhiteSpace(website) || IsThirdPartySite(website)) score += 15;
        return Math.Clamp(score, 0, 100);
    }

    /// <summary>Próximo contato depois de registrar o toque número <paramref name="touches"/> (1 = o primeiro).</summary>
    public static DateTime? NextTouchAfter(int touches, DateTime now) =>
        touches >= 1 && touches <= DaysUntilNextTouch.Length ? now.AddDays(DaysUntilNextTouch[touches - 1]) : null;

    /// <summary>Resultado de registrar um contato: situação nova e próxima ação.</summary>
    public sealed record TouchOutcome(string Status, int Touches, DateTime? NextActionAt);

    /// <summary>
    /// Registra um contato feito agora. Lead novo vira "contatado" e segue a cadência; quem já respondeu
    /// ou está em teste recebe acompanhamento em 2 dias. "Não contatar" recusa (null).
    /// </summary>
    public static TouchOutcome? Touch(string status, int touches, DateTime now)
    {
        if (status == DoNotContact) return null;
        var count = touches + 1;
        return status switch
        {
            New or Contacted => new TouchOutcome(Contacted, count, NextTouchAfter(count, now)),
            Replied or Trial => new TouchOutcome(status, count, now.AddDays(2)),
            Scheduled => new TouchOutcome(status, count, now.AddDays(1)), // lembrete/confirmação da chamada
            _ => new TouchOutcome(status, count, null), // ativo/perdido (retomada feita): só conta o contato
        };
    }

    /// <summary>Próxima ação padrão ao mudar de situação à mão (null = sem próxima ação).</summary>
    public static DateTime? NextActionForStatus(string status, DateTime? current, DateTime now) => status switch
    {
        Replied => current ?? now.AddDays(1),
        Scheduled => current ?? now.AddDays(1),
        Trial => current ?? now.AddDays(2),
        // Perdido e "usa outro sistema" aceitam data de retomada (current = a enviada no pedido); sem ela, saem da fila.
        Lost or OtherSystem => current,
        Active or DoNotContact => null,
        _ => current,
    };

    /// <summary>Campanha do link de cadastro enviado ao lead (gravada em platform_stores.SignupUtmCampaign).</summary>
    public static string CampaignFor(Guid prospectId) => "lead-" + prospectId.ToString("N");

    /// <summary>"lead-{id}" → id; outro texto → null.</summary>
    public static Guid? ProspectIdFromCampaign(string? campaign) =>
        campaign is not null && campaign.StartsWith("lead-", StringComparison.Ordinal)
            && Guid.TryParseExact(campaign[5..], "N", out var id) ? id : null;

    /// <summary>Nome/cidade para comparar: minúsculas, sem acento e sem espaços repetidos.</summary>
    public static string NameKey(string? value)
    {
        var text = (value ?? "").Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var chars = text.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark);
        return string.Join(' ', new string(chars.ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Por que dois leads parecem a mesma loja ("mesmo WhatsApp", "mesmo Instagram", "mesmo nome e cidade") ou null.
    /// Nome igual só conta com a mesma cidade (ou cidade vazia em um dos dois).
    /// </summary>
    public static string? DuplicateReason(string name, string? city, string? whatsApp, string? instagram,
        string otherName, string? otherCity, string? otherWhatsApp, string? otherInstagram)
    {
        if (whatsApp is not null && whatsApp == otherWhatsApp) return "mesmo WhatsApp";
        if (instagram is not null && string.Equals(instagram, otherInstagram, StringComparison.OrdinalIgnoreCase)) return "mesmo Instagram";
        if (NameKey(name).Length > 0 && NameKey(name) == NameKey(otherName))
        {
            var a = NameKey(city);
            var b = NameKey(otherCity);
            if (a.Length == 0 || b.Length == 0 || a == b) return "mesmo nome e cidade";
        }
        return null;
    }

    /// <summary>
    /// Segmento do lead importado da busca. O que o mapa indica pelo nome/etiquetas (ex.: "Castro Salgaderia" → salgaderia)
    /// vence o segmento escolhido na busca, que traz todo fast food; "lanchonete" é o palpite genérico de qualquer
    /// fast food e não substitui uma escolha mais específica (busca por hamburgueria continua hamburgueria).
    /// </summary>
    public static string? ImportSegment(string? chosen, string? hint) =>
        hint is not null && (hint != "lanchonete" || chosen is null) ? hint : chosen ?? hint;

    /// <summary>Origem da posição do lead (prospects.GeoSource).</summary>
    public const string GeoMap = "mapa";
    public const string GeoAddress = "endereco";
    public const string GeoCity = "cidade";
    public const string GeoFailed = "falhou";

    /// <summary>
    /// Texto para localizar o lead quando ele não veio do mapa: endereço + cidade/UF (posição do endereço) ou,
    /// sem endereço, só a cidade (posição aproximada, o centro). Sem cidade nem endereço → null.
    /// </summary>
    public static (string Query, string Source)? GeocodeQuery(string? address, string? city, string? state)
    {
        var place = string.Join(" - ", new[] { city?.Trim(), state?.Trim() }.Where(x => !string.IsNullOrEmpty(x)));
        var street = address?.Trim();
        if (!string.IsNullOrEmpty(street))
            return (string.Join(", ", new[] { street, place, "Brasil" }.Where(x => !string.IsNullOrEmpty(x))), GeoAddress);
        if (!string.IsNullOrEmpty(city?.Trim())) return ($"{place}, Brasil", GeoCity);
        return null;
    }

    /// <summary>Posição plausível no Brasil (descarta 0,0 e lixo de geocodificador).</summary>
    public static bool IsInBrazil(double lat, double lon) => lat is >= -34.0 and <= 5.5 && lon is >= -74.5 and <= -28.5;

    /// <summary>"@Loja.Exemplo" ou URL do Instagram → "loja.exemplo"; texto inválido → null.</summary>
    public static string? NormalizeInstagram(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        var idx = v.IndexOf("instagram.com/", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0) v = v[(idx + "instagram.com/".Length)..];
        v = v.Split('/', '?', '#')[0].TrimStart('@').ToLowerInvariant();
        if (v.Length is 0 or > 30 || v.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '_'))) return null;
        return v;
    }
}
