using Catalog.Api.Data;
using Catalog.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Services;

/// <summary>
/// Garçom padrão de cada loja: criado junto com o cadastro e, no boot, nas lojas que
/// ainda não têm nenhum garçom. O nome de usuário é único por loja ("garcom-{slug}")
/// porque <c>admin_users.Username</c> tem índice único global e o login não informa a
/// loja. Senha e PIN iniciais são de demonstração: o lojista troca na aba Equipe.
/// Nenhum garçom existente é alterado e lojas protegidas (a Fabin) ficam de fora.
/// </summary>
public static class DefaultStoreWaiter
{
    public const string Password = "123456";
    public const string Pin = "1234";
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
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(Password),
            PinHash = BCrypt.Net.BCrypt.HashPassword(Pin),
            Role = StaffRoles.Garçom,
            DisplayName = DisplayName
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
}
