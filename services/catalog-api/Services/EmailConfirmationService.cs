using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Catalog.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Services;

/// <summary>
/// Confirmação do e-mail do cadastro com criação de senha: o lojista recebe um link
/// "Confirmar e criar senha" (válido por Email:ConfirmationHours, padrão 48 h). Abrir o link e
/// definir a senha confirma o e-mail e substitui a senha temporária. Nenhuma senha vai por e-mail.
/// Só para usuários do cadastro (o primeiro link é criado no provisionamento).
/// </summary>
public sealed class EmailConfirmationService(
    CatalogDbContext db,
    IEmailSender email,
    IConfiguration config,
    TimeProvider clock,
    ILogger<EmailConfirmationService> logger)
{
    public const int ResendCooldownMinutes = 2;
    public const int MaxLinksPerDay = 5;

    public sealed record Status(bool Enabled, string? Email, bool Confirmed, bool Pending, DateTime? LastSentAt);

    /// <summary>State: valid | expired | used | invalid.</summary>
    public sealed record LinkInfo(string State, string? StoreName, string? StoreSlug, string? Email);

    public enum ConfirmOutcome { Ok, Invalid, Expired, Used }

    public enum ResendOutcome { Sent, Disabled, AlreadyConfirmed, TooSoon, DailyLimit, NotEligible, SendFailed }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private int ValidHours => Math.Clamp(config.GetValue("Email:ConfirmationHours", 48), 1, 24 * 14);

    /// <summary>Cria o link e envia o e-mail para o dono da loja recém-criada. Nunca lança.</summary>
    public async Task<bool> SendForNewStoreAsync(string username, string storeName, string storeSlug, CancellationToken ct = default)
    {
        try
        {
            var user = await FindUserAsync(username, ct);
            if (user is null || !IsEmail(user.Username)) return false;
            return await CreateAndSendAsync(user, storeName, storeSlug, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Falha ao preparar o e-mail de confirmação do cadastro da loja {Slug}.", storeSlug);
            return false;
        }
    }

    /// <summary>Reenvio pelo painel da loja (limite: um a cada 2 min e 5 por dia).</summary>
    public async Task<ResendOutcome> ResendAsync(string username, CancellationToken ct = default)
    {
        if (!email.IsEnabled) return ResendOutcome.Disabled;
        var user = await FindUserAsync(username, ct);
        if (user is null || !IsEmail(user.Username)) return ResendOutcome.NotEligible;
        if (user.EmailConfirmedAt is not null) return ResendOutcome.AlreadyConfirmed;

        var links = await db.EmailConfirmationTokens.AsNoTracking()
            .Where(t => t.AdminUserId == user.Id)
            .OrderByDescending(t => t.CreatedAt)
            .Take(MaxLinksPerDay + 1)
            .ToListAsync(ct);
        var last = links.FirstOrDefault();
        if (last is null) return ResendOutcome.NotEligible; // usuário que não veio do cadastro
        if (last.CreatedAt > Now.AddMinutes(-ResendCooldownMinutes)) return ResendOutcome.TooSoon;
        if (links.Count(t => t.CreatedAt > Now.AddDays(-1)) >= MaxLinksPerDay) return ResendOutcome.DailyLimit;

        return await CreateAndSendAsync(user, last.StoreName, last.StoreSlug, ct)
            ? ResendOutcome.Sent
            : ResendOutcome.SendFailed;
    }

    public async Task<Status> GetStatusAsync(string username, CancellationToken ct = default)
    {
        var user = await FindUserAsync(username, ct);
        if (user is null) return new Status(email.IsEnabled, null, false, false, null);
        var lastSent = await db.EmailConfirmationTokens.AsNoTracking()
            .Where(t => t.AdminUserId == user.Id)
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => (DateTime?)t.CreatedAt)
            .FirstOrDefaultAsync(ct);
        return new Status(email.IsEnabled, user.Username, user.EmailConfirmedAt is not null, lastSent is not null, lastSent);
    }

    /// <summary>Situação do link (tela "Confirmar e criar senha"), sem consumi-lo.</summary>
    public async Task<LinkInfo> InspectAsync(string? token, CancellationToken ct = default)
    {
        var link = await FindLinkAsync(token, ct);
        if (link is null) return new LinkInfo("invalid", null, null, null);
        var state = link.UsedAt is not null ? "used" : link.ExpiresAt <= Now ? "expired" : "valid";
        return new LinkInfo(state, link.StoreName, link.StoreSlug, MaskEmail(link.Email));
    }

    /// <summary>Confirma o e-mail e define a senha (a senha já vem validada).</summary>
    public async Task<(ConfirmOutcome Outcome, string? StoreSlug, string? Username)> ConfirmAsync(string? token, string newPassword, CancellationToken ct = default)
    {
        var link = await FindLinkAsync(token, ct, tracked: true);
        if (link is null) return (ConfirmOutcome.Invalid, null, null);
        if (link.UsedAt is not null) return (ConfirmOutcome.Used, link.StoreSlug, null);
        if (link.ExpiresAt <= Now) return (ConfirmOutcome.Expired, link.StoreSlug, null);

        var user = await db.AdminUsers.FirstOrDefaultAsync(u => u.Id == link.AdminUserId, ct);
        if (user is null || !string.Equals(user.Username, link.Email, StringComparison.OrdinalIgnoreCase))
            return (ConfirmOutcome.Invalid, null, null);

        var now = Now;
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        user.MustChangePassword = false;
        user.EmailConfirmedAt ??= now;
        link.UsedAt = now;
        // Os outros links pendentes deste usuário deixam de valer.
        var others = await db.EmailConfirmationTokens
            .Where(t => t.AdminUserId == user.Id && t.Id != link.Id && t.UsedAt == null && t.ExpiresAt > now)
            .ToListAsync(ct);
        foreach (var other in others) other.ExpiresAt = now;
        await db.SaveChangesAsync(ct);
        return (ConfirmOutcome.Ok, link.StoreSlug, user.Username);
    }

    private async Task<bool> CreateAndSendAsync(AdminUserEntity user, string storeName, string storeSlug, CancellationToken ct)
    {
        var now = Now;
        var token = NewToken();
        // Um link vale por vez: os anteriores ainda pendentes expiram.
        var pending = await db.EmailConfirmationTokens
            .Where(t => t.AdminUserId == user.Id && t.UsedAt == null && t.ExpiresAt > now)
            .ToListAsync(ct);
        foreach (var old in pending) old.ExpiresAt = now;

        db.EmailConfirmationTokens.Add(new EmailConfirmationTokenEntity
        {
            AdminUserId = user.Id,
            StoreId = user.StoreId,
            Email = user.Username,
            StoreName = Truncate(storeName, 160),
            StoreSlug = Truncate(storeSlug, 80),
            TokenHash = Hash(token),
            CreatedAt = now,
            ExpiresAt = now.AddHours(ValidHours),
        });
        await db.SaveChangesAsync(ct);

        var baseUrl = (config["PublicApp:BaseUrl"] ?? "https://wadelivery.com.br").TrimEnd('/');
        var link = $"{baseUrl}/confirmar-email?token={Uri.EscapeDataString(token)}";
        return await email.SendAsync(BuildMessage(user.Username, storeName, link, ValidHours), ct);
    }

    public static EmailMessage BuildMessage(string to, string storeName, string link, int validHours)
    {
        var name = WebUtility.HtmlEncode(storeName);
        var href = WebUtility.HtmlEncode(link);
        var subject = $"Confirme seu e-mail e crie sua senha — {storeName}";
        var html = $"""
            <!DOCTYPE html>
            <html lang="pt-BR"><body style="margin:0;padding:24px;background:#f3f4f6;font-family:Arial,Helvetica,sans-serif;color:#1f2937">
              <div style="max-width:520px;margin:0 auto;background:#ffffff;border-radius:12px;padding:28px">
                <h1 style="font-size:20px;margin:0 0 12px">Sua loja {name} está no ar!</h1>
                <p style="margin:0 0 16px;line-height:1.5">Confirme este e-mail e crie a senha do painel da loja. Com o e-mail confirmado, você recebe os avisos da plataforma neste endereço.</p>
                <p style="margin:24px 0;text-align:center">
                  <a href="{href}" style="display:inline-block;background:#1f6feb;color:#ffffff;text-decoration:none;font-weight:bold;padding:12px 22px;border-radius:8px">Confirmar e criar senha</a>
                </p>
                <p style="margin:0 0 8px;font-size:13px;color:#6b7280">O link vale por {validHours} horas. Se o botão não funcionar, copie e cole no navegador:</p>
                <p style="margin:0 0 16px;font-size:13px;word-break:break-all"><a href="{href}" style="color:#1f6feb">{href}</a></p>
                <p style="margin:0;font-size:12px;color:#9ca3af">Se você não criou esta loja, ignore este e-mail.</p>
              </div>
            </body></html>
            """;
        var text = $"""
            Sua loja {storeName} está no ar!

            Confirme este e-mail e crie a senha do painel da loja:
            {link}

            O link vale por {validHours} horas. Se você não criou esta loja, ignore este e-mail.
            """;
        return new EmailMessage(to, subject, html, text);
    }

    private async Task<AdminUserEntity?> FindUserAsync(string username, CancellationToken ct)
    {
        var normalized = (username ?? "").Trim().ToLowerInvariant();
        if (normalized.Length == 0) return null;
        return await db.AdminUsers.FirstOrDefaultAsync(u => u.Username.ToLower() == normalized, ct);
    }

    private async Task<EmailConfirmationTokenEntity?> FindLinkAsync(string? token, CancellationToken ct, bool tracked = false)
    {
        var value = (token ?? "").Trim();
        if (value.Length is < 20 or > 100) return null;
        var hash = Hash(value);
        var query = tracked ? db.EmailConfirmationTokens : db.EmailConfirmationTokens.AsNoTracking();
        return await query.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
    }

    private static string NewToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static bool IsEmail(string? value) => MailAddress.TryCreate(value, out _);

    private static string Truncate(string? value, int max)
    {
        var text = (value ?? "").Trim();
        return text.Length > max ? text[..max] : text;
    }

    /// <summary>"joao.silva@gmail.com" → "jo•••@gmail.com" (a tela do link não expõe o endereço inteiro).</summary>
    public static string MaskEmail(string? value)
    {
        var text = (value ?? "").Trim();
        var at = text.IndexOf('@');
        if (at <= 0) return "";
        var local = text[..at];
        return $"{local[..Math.Min(2, local.Length)]}•••{text[at..]}";
    }
}
