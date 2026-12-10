using System.Security.Cryptography;
using Catalog.Api.Data;
using Catalog.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Services;

/// <summary>
/// Garçom padrão de cada loja: criado junto com o cadastro e, no boot, nas lojas que
/// ainda não têm nenhum garçom. O nome de usuário é único por loja ("garcom-{slug}")
/// porque <c>admin_users.Username</c> tem índice único global e o login não informa a
/// loja. Segurança: o usuário é previsível (o slug é público), então o garçom nasce com
/// uma senha aleatória que ninguém conhece e sem PIN — não entra até o lojista definir a
/// senha e o PIN na aba Equipe. Lojas protegidas (a Fabin) ficam de fora.
/// </summary>
public static class DefaultStoreWaiter
{
    // Senha e PIN que o garçom padrão tinha até 10/12/2026 (conhecidos por qualquer um).
    // Usados só para achar e trocar as contas antigas no boot (HardenKnownCredentialsAsync).
    internal const string LegacyPassword = "123456";
    internal const string LegacyPin = "1234";
    public const string DisplayName = "Garçom";
    public const string UsernamePrefix = "garcom-";
    public const int MaxUsernameLength = 64;

    /// <summary>Nome do garçom padrão da loja, dentro das regras de usuário (letras, números, _ e -).</summary>
    public static string UsernameFor(string? slug, int storeId)
    {
        // Mesma normalização do slug da loja (minúsculas, sem acento, hífen no lugar de espaço).
        var cleaned = CatalogInputValidation.NormalizeTenantSlug(slug) ?? string.Empty;
        if (cleaned.Length == 0) cleaned = $"loja{storeId}";

        var max = MaxUsernameLength - UsernamePrefix.Length;
        if (cleaned.Length > max) cleaned = cleaned[..max].TrimEnd('-', '_');
        if (cleaned.Length == 0) cleaned = $"loja{storeId}";
        return UsernamePrefix + cleaned;
    }

    public static bool IsWaiterRole(string? role) =>
        string.Equals(role, StaffRoles.Garçom, StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, "Garcom", StringComparison.OrdinalIgnoreCase);

    /// <summary>A loja já tem um garçom cadastrado (de qualquer nome)?</summary>
    public static async Task<bool> HasWaiterAsync(CatalogDbContext db, int storeId, CancellationToken ct = default)
    {
        // Lê os papéis da loja e normaliza em memória: aceita "Garçom", "Garcom" e variações de caixa.
        var roles = await db.AdminUsers.AsNoTracking()
            .Where(u => u.StoreId == storeId)
            .Select(u => u.Role)
            .ToListAsync(ct);
        return roles.Any(IsWaiterRole);
    }

    /// <summary>
    /// Adiciona o garçom padrão quando a loja ainda não tem nenhum garçom.
    /// Não salva: o chamador controla a transação (o cadastro salva tudo junto).
    /// Devolve o usuário criado ou nulo quando a loja já tinha garçom.
    /// </summary>
    public static async Task<AdminUserEntity?> EnsureAsync(
        CatalogDbContext db,
        int storeId,
        string? slug,
        CancellationToken ct = default)
    {
        if (await HasWaiterAsync(db, storeId, ct)) return null;

        var username = await UniqueUsernameAsync(db, slug, storeId, ct);
        var user = new AdminUserEntity
        {
            StoreId = storeId,
            Username = username,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(RandomSecret()),
            PinHash = null,
            Role = StaffRoles.Garçom,
            DisplayName = DisplayName,
            // Ao definir a senha na Equipe ela continua temporária: o garçom troca no 1º acesso.
            MustChangePassword = true
        };
        db.AdminUsers.Add(user);
        return user;
    }

    /// <summary>Nome livre: o slug é único, mas nomes longos são truncados e podem colidir.</summary>
    private static async Task<string> UniqueUsernameAsync(
        CatalogDbContext db,
        string? slug,
        int storeId,
        CancellationToken ct)
    {
        var candidate = UsernameFor(slug, storeId);
        var attempt = 1;
        while (await db.AdminUsers.AnyAsync(u => u.Username == candidate, ct))
        {
            attempt++;
            if (attempt > 50) throw new InvalidOperationException("Não foi possível gerar o usuário do garçom padrão.");
            candidate = UsernameFor($"{slug}-{storeId}-{attempt}", storeId);
        }
        return candidate;
    }

    /// <summary>Senha aleatória (256 bits) que ninguém recebe: a conta só entra depois de redefinida.</summary>
    public static string RandomSecret() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>A conta é um garçom padrão (garcom-…) com o papel de garçom?</summary>
    public static bool IsDefaultWaiter(AdminUserEntity user) =>
        IsWaiterRole(user.Role)
        && user.Username.StartsWith(UsernamePrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>O hash confere com o segredo? Hash inválido ou vazio = não confere.</summary>
    public static bool Matches(string? secret, string? hash)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrWhiteSpace(hash)) return false;
        try
        {
            return BCrypt.Net.BCrypt.Verify(secret, hash);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Troca as credenciais conhecidas de um garçom padrão: senha 123456 vira uma senha aleatória
    /// (troca obrigatória quando o lojista redefinir) e o PIN 1234 é apagado. Devolve true se mudou.
    /// Senhas e PINs escolhidos pelo lojista nunca são alterados.
    /// </summary>
    public static bool HardenKnownCredentials(AdminUserEntity user)
    {
        if (!IsDefaultWaiter(user)) return false;
        var changed = false;
        if (Matches(LegacyPassword, user.PasswordHash))
        {
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(RandomSecret());
            user.MustChangePassword = true;
            changed = true;
        }
        if (Matches(LegacyPin, user.PinHash))
        {
            user.PinHash = null;
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Boot: aplica <see cref="HardenKnownCredentials"/> a todos os garçons padrão (admin_users
    /// não tem RLS). Idempotente: depois da troca o hash antigo não confere mais.
    /// </summary>
    public static async Task<int> HardenKnownCredentialsAsync(CatalogDbContext db, CancellationToken ct = default)
    {
        var candidates = await db.AdminUsers
            .Where(u => u.Username.StartsWith(UsernamePrefix))
            .ToListAsync(ct);
        var changed = candidates.Count(HardenKnownCredentials);
        if (changed > 0) await db.SaveChangesAsync(ct);
        return changed;
    }
}
