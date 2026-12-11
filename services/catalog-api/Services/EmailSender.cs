using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Net.Mime;

namespace Catalog.Api.Services;

public sealed record EmailMessage(string To, string Subject, string Html, string Text);

/// <summary>Envio de e-mails transacionais (confirmação do cadastro e aviso interno de loja nova).</summary>
public interface IEmailSender
{
    /// <summary>true quando o envio está ligado e configurado (Email:Enabled + remetente + Brevo ou SMTP).</summary>
    bool IsEnabled { get; }
    /// <summary>true quando há remetente e um meio de envio (chave do Brevo ou servidor SMTP), mesmo com Email:Enabled desligado.</summary>
    bool IsConfigured { get; }
    /// <summary>
    /// Envia a mensagem; false quando desligado ou se o serviço recusar (o erro vai para o log).
    /// <paramref name="internalNotice"/> = aviso para a própria plataforma (não para o lojista): basta o envio
    /// configurado, sem exigir Email:Enabled, que liga os e-mails aos lojistas.
    /// </summary>
    Task<bool> SendAsync(EmailMessage message, CancellationToken ct = default, bool internalNotice = false);
}

/// <summary>
/// Dois meios de envio, escolhidos pela configuração:
/// <list type="bullet">
/// <item><b>API do Brevo</b> (HTTPS, <c>Email:Brevo:ApiKey</c>): usado quando a chave existe. Necessário onde o
/// SMTP de saída é bloqueado (a Railway bloqueia as portas SMTP fora do plano Pro). O remetente
/// (<c>Email:From</c>) precisa estar validado no Brevo.</item>
/// <item><b>SMTP</b> de qualquer provedor, sem biblioteca extra: Email:Smtp:Host, Email:Smtp:Port (587 com
/// STARTTLS; a 465 com TLS implícito não é suportada pelo SmtpClient), Email:Smtp:Username,
/// Email:Smtp:Password e Email:Smtp:EnableSsl (padrão true).</item>
/// </list>
/// Comuns: Email:Enabled, Email:From e Email:FromName. A chave do Brevo vai só no cabeçalho <c>api-key</c>
/// e nunca para o log.
/// </summary>
public sealed class SmtpEmailSender(IConfiguration config, ILogger<SmtpEmailSender> logger, IHttpClientFactory? httpClientFactory = null) : IEmailSender
{
    public const string BrevoHttpClientName = "brevo";
    public const string BrevoSendUrl = "https://api.brevo.com/v3/smtp/email";

    private string Host => (config["Email:Smtp:Host"] ?? "").Trim();
    private string From => (config["Email:From"] ?? "").Trim();
    private string FromName => (config["Email:FromName"] ?? "WaDelivery").Trim();
    private string BrevoApiKey => (config["Email:Brevo:ApiKey"] ?? "").Trim();

    /// <summary>true quando o envio sai pela API do Brevo (chave configurada).</summary>
    public bool UsesBrevo => BrevoApiKey.Length > 0;

    public bool IsConfigured => From.Length > 0 && (UsesBrevo || Host.Length > 0);
    public bool IsEnabled => config.GetValue("Email:Enabled", false) && IsConfigured;

    public async Task<bool> SendAsync(EmailMessage message, CancellationToken ct = default, bool internalNotice = false)
    {
        if (internalNotice ? !IsConfigured : !IsEnabled)
        {
            logger.LogInformation("E-mail não enviado (Email:Enabled desligado ou envio sem configuração): {Subject}", message.Subject);
            return false;
        }

        return UsesBrevo ? await SendBrevoAsync(message, ct) : await SendSmtpAsync(message, ct);
    }

    /// <summary>Corpo da API transacional do Brevo (POST /v3/smtp/email). Exposto para teste.</summary>
    public static object BrevoPayload(EmailMessage message, string from, string fromName) => new
    {
        sender = new { name = fromName, email = from },
        to = new[] { new { email = message.To } },
        subject = message.Subject,
        htmlContent = message.Html,
        textContent = message.Text,
    };

    private async Task<bool> SendBrevoAsync(EmailMessage message, CancellationToken ct)
    {
        if (httpClientFactory is null)
        {
            logger.LogWarning("E-mail \"{Subject}\" não enviado: cliente HTTP do Brevo indisponível.", message.Subject);
            return false;
        }

        try
        {
            var client = httpClientFactory.CreateClient(BrevoHttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, BrevoSendUrl)
            {
                Content = JsonContent.Create(BrevoPayload(message, From, FromName)),
            };
            request.Headers.TryAddWithoutValidation("api-key", BrevoApiKey);
            request.Headers.Accept.ParseAdd("application/json");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var response = await client.SendAsync(request, timeout.Token);
            if (response.IsSuccessStatusCode) return true;

            // A resposta de erro do Brevo não traz a chave; só o começo dela vai para o log.
            var body = await response.Content.ReadAsStringAsync(CancellationToken.None);
            logger.LogWarning("Brevo recusou o e-mail \"{Subject}\" (HTTP {Status}): {Body}",
                message.Subject, (int)response.StatusCode, body.Length > 200 ? body[..200] : body);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            logger.LogWarning("Brevo indisponível para o e-mail \"{Subject}\" ({Type}).", message.Subject, ex.GetType().Name);
            return false;
        }
    }

    private async Task<bool> SendSmtpAsync(EmailMessage message, CancellationToken ct)
    {
        try
        {
            using var mail = new MailMessage
            {
                From = new MailAddress(From, FromName),
                Subject = message.Subject,
                SubjectEncoding = System.Text.Encoding.UTF8,
                BodyEncoding = System.Text.Encoding.UTF8,
                Body = message.Text,
                IsBodyHtml = false,
            };
            mail.To.Add(new MailAddress(message.To));
            mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(message.Html, System.Text.Encoding.UTF8, MediaTypeNames.Text.Html));

            using var client = new SmtpClient(Host, config.GetValue("Email:Smtp:Port", 587))
            {
                EnableSsl = config.GetValue("Email:Smtp:EnableSsl", true),
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Timeout = 15000,
            };
            var user = (config["Email:Smtp:Username"] ?? "").Trim();
            if (user.Length > 0)
                client.Credentials = new NetworkCredential(user, config["Email:Smtp:Password"] ?? "");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            await client.SendMailAsync(mail, timeout.Token);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Falha ao enviar e-mail \"{Subject}\" pelo SMTP {Host}.", message.Subject, Host);
            return false;
        }
    }
}
