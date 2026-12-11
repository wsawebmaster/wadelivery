using System.Net;
using System.Net.Mail;
using System.Net.Mime;

namespace Catalog.Api.Services;

public sealed record EmailMessage(string To, string Subject, string Html, string Text);

/// <summary>Envio de e-mails transacionais (confirmação do cadastro).</summary>
public interface IEmailSender
{
    /// <summary>true quando o envio está ligado e configurado (Email:Enabled + servidor + remetente).</summary>
    bool IsEnabled { get; }
    /// <summary>true quando há servidor e remetente, mesmo com Email:Enabled desligado.</summary>
    bool IsConfigured { get; }
    /// <summary>
    /// Envia a mensagem; false quando desligado ou se o servidor recusar (o erro vai para o log).
    /// <paramref name="internalNotice"/> = aviso para a própria plataforma (não para o lojista): basta o SMTP
    /// configurado, sem exigir Email:Enabled, que liga os e-mails aos lojistas.
    /// </summary>
    Task<bool> SendAsync(EmailMessage message, CancellationToken ct = default, bool internalNotice = false);
}

/// <summary>
/// SMTP de qualquer provedor (Zoho, Locaweb, Hostinger, Brevo, Google Workspace…), sem biblioteca
/// extra. Configuração: Email:Enabled, Email:From, Email:FromName, Email:Smtp:Host, Email:Smtp:Port
/// (587 com STARTTLS; a porta 465 com TLS implícito não é suportada pelo SmtpClient),
/// Email:Smtp:Username, Email:Smtp:Password e Email:Smtp:EnableSsl (padrão true).
/// </summary>
public sealed class SmtpEmailSender(IConfiguration config, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private string Host => (config["Email:Smtp:Host"] ?? "").Trim();
    private string From => (config["Email:From"] ?? "").Trim();

    public bool IsConfigured => Host.Length > 0 && From.Length > 0;
    public bool IsEnabled => config.GetValue("Email:Enabled", false) && IsConfigured;

    public async Task<bool> SendAsync(EmailMessage message, CancellationToken ct = default, bool internalNotice = false)
    {
        if (internalNotice ? !IsConfigured : !IsEnabled)
        {
            logger.LogInformation("E-mail não enviado (Email:Enabled desligado ou SMTP sem configuração): {Subject}", message.Subject);
            return false;
        }

        try
        {
            using var mail = new MailMessage
            {
                From = new MailAddress(From, (config["Email:FromName"] ?? "WaDelivery").Trim()),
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
