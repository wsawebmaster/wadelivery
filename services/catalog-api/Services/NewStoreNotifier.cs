using System.Net.Http.Json;
using Catalog.Api.Models;

namespace Catalog.Api.Services;

/// <summary>Dados de uma loja recém-cadastrada que podem sair para um serviço externo (sem dados pessoais do dono).</summary>
public sealed record NewStoreNotice(
    int StoreId,
    string Name,
    string Slug,
    string? Segment,
    string? City,
    string? State,
    string? Plan,
    bool TrialDenied,
    string? Origin);

/// <summary>Aviso ao dono da plataforma quando uma loja se cadastra.</summary>
public interface INewStoreNotifier
{
    /// <summary>Dispara o aviso em segundo plano; nunca lança nem atrasa o cadastro.</summary>
    void NotifyInBackground(NewStoreNotice notice);
}

/// <summary>
/// Telegram (bot só de envio: <c>sendMessage</c>, sem webhook nem leitura) e e-mail interno, os dois a
/// cada cadastro (um falhar não impede o outro). Desligado por padrão. O e-mail usa o SMTP de Email:*
/// mesmo com Email:Enabled desligado (essa chave liga só os e-mails aos lojistas).
/// Configuração: Notify:Enabled, Notify:Telegram:BotToken, Notify:Telegram:ChatId, Notify:Email:To e
/// Notify:AdminBaseUrl. A mensagem tem só nome, slug, segmento, plano, cidade e origem da loja: e-mail,
/// WhatsApp, documento e senha do dono nunca saem daqui.
/// </summary>
public sealed class NewStoreNotifier(
    IConfiguration config,
    IHttpClientFactory httpClientFactory,
    IEmailSender emailSender,
    ILogger<NewStoreNotifier> logger) : INewStoreNotifier
{
    public const string HttpClientName = "notify";
    private const int MaxFieldLength = 80;

    private string BotToken => (config["Notify:Telegram:BotToken"] ?? "").Trim();
    private string ChatId => (config["Notify:Telegram:ChatId"] ?? "").Trim();
    private string EmailTo => (config["Notify:Email:To"] ?? "").Trim();

    public bool IsEnabled => config.GetValue("Notify:Enabled", false);
    public bool TelegramConfigured => BotToken.Length > 0 && ChatId.Length > 0;

    public void NotifyInBackground(NewStoreNotice notice)
    {
        if (!IsEnabled) return;
        _ = Task.Run(async () =>
        {
            try { await NotifyAsync(notice, CancellationToken.None); }
            catch (Exception ex) { logger.LogWarning(ex, "Falha ao avisar sobre a nova loja {Slug}.", notice.Slug); }
        });
    }

    /// <summary>
    /// Envia o aviso por todos os canais configurados (Telegram e e-mail, cada um independente do outro);
    /// true quando algum entregou. Exposto para teste.
    /// </summary>
    public async Task<bool> NotifyAsync(NewStoreNotice notice, CancellationToken ct)
    {
        if (!IsEnabled) return false;
        var text = BuildText(notice, config["Notify:AdminBaseUrl"] ?? config["PublicApp:BaseUrl"]);

        // O aviso é interno: basta o SMTP configurado (Email:Enabled liga os e-mails aos lojistas, e fica à parte).
        var emailConfigured = EmailTo.Length > 0 && emailSender.IsConfigured;
        if (!TelegramConfigured && !emailConfigured)
        {
            logger.LogInformation("Nova loja {Slug} sem canal de aviso disponível (Telegram/e-mail).", notice.Slug);
            return false;
        }

        var telegram = TelegramConfigured ? SendTelegramAsync(text, ct) : Task.FromResult(false);
        var email = Task.FromResult(false);
        if (emailConfigured)
        {
            var subject = $"Nova loja: {Clean(notice.Name)}";
            var html = "<pre style=\"font-family:inherit\">" + System.Net.WebUtility.HtmlEncode(text) + "</pre>";
            email = emailSender.SendAsync(new EmailMessage(EmailTo, subject, html, text), ct, internalNotice: true);
        }

        var results = await Task.WhenAll(telegram, email);
        if (!results[0] && !results[1])
            logger.LogWarning("Nenhum canal entregou o aviso da nova loja {Slug}.", notice.Slug);
        return results[0] || results[1];
    }

    private async Task<bool> SendTelegramAsync(string text, CancellationToken ct)
    {
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            var url = $"https://api.telegram.org/bot{BotToken}/sendMessage";
            using var response = await client.PostAsJsonAsync(url,
                new { chat_id = ChatId, text, disable_web_page_preview = true }, timeout.Token);
            if (response.IsSuccessStatusCode) return true;
            // O token nunca vai para o log (nem na URL): só o status.
            logger.LogWarning("Telegram recusou o aviso de nova loja (HTTP {Status}).", (int)response.StatusCode);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            logger.LogWarning("Telegram indisponível para o aviso de nova loja ({Type}).", ex.GetType().Name);
            return false;
        }
    }

    /// <summary>Texto simples do aviso. Os campos vêm do formulário público, então são limpos e limitados.</summary>
    public static string BuildText(NewStoreNotice n, string? adminBaseUrl)
    {
        var plan = n.TrialDenied
            ? $"{Clean(n.Plan) ?? "plano pago"} (teste já usado)"
            : Clean(n.Plan) ?? "Teste Grátis";
        var place = string.Join("/", new[] { Clean(n.City), Clean(n.State) }.Where(s => !string.IsNullOrEmpty(s)));
        var lines = new List<string>
        {
            "🆕 Nova loja cadastrada",
            $"Loja: {Clean(n.Name) ?? n.Slug}",
            $"Endereço: /{Clean(n.Slug)}",
            $"Segmento: {Clean(n.Segment) ?? "não informado"}",
            $"Plano: {plan}",
        };
        if (place.Length > 0) lines.Add($"Cidade: {place}");
        lines.Add($"Origem: {Clean(n.Origin) ?? "direto"}");
        var baseUrl = (adminBaseUrl ?? "").Trim().TrimEnd('/');
        if (baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || baseUrl.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase))
            lines.Add($"Painel: {baseUrl}/admin/lojas");
        return string.Join("\n", lines);
    }

    public static NewStoreNotice From(CriarLojaRequest request, CreateCompleteStoreResult result)
    {
        var origin = SignupAttribution.From(request);
        return new NewStoreNotice(
            result.StoreId,
            (request.Nome ?? "").Trim(),
            result.Slug,
            request.Segmento,
            request.Cidade,
            request.Estado,
            result.Plan,
            result.TrialDenied,
            origin.UtmSource ?? origin.HowFound ?? origin.Referrer);
    }

    /// <summary>Uma linha, sem caracteres de controle, no máximo 80 caracteres; vazio vira null.</summary>
    private static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var chars = value.Where(c => !char.IsControl(c)).ToArray();
        var text = new string(chars).Trim();
        if (text.Length == 0) return null;
        return text.Length > MaxFieldLength ? text[..MaxFieldLength] : text;
    }
}
