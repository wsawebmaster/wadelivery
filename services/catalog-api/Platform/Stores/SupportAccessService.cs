using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Catalog.Api.Data;
using Catalog.Api.Models;
using Catalog.Api.MultiTenancy;
using Catalog.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Platform.Stores;

/// <summary>Código de uso único emitido ao Dev para abrir o painel de uma loja (nunca o token).</summary>
public sealed record SupportAccessIssued(string Code, int StoreId, string Slug, int ExpiresInSeconds);

public sealed record SupportAccessExchangeRequest(string? Code);

/// <summary>Quem pediu o acesso e para qual loja; guardado só em memória, por hash do código.</summary>
public sealed record SupportAccessGrant(int StoreId, string Actor);

/// <summary>
/// Códigos de acesso de suporte: aleatórios (32 bytes), guardados só pelo SHA-256, válidos por pouco
/// tempo e consumidos na primeira troca. Em memória: vale no processo que emitiu.
/// </summary>
public sealed class SupportAccessCodes(TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    private sealed record Entry(SupportAccessGrant Grant, DateTimeOffset ExpiresAt);

    private readonly ConcurrentDictionary<string, Entry> _entries = new();

    public static string Hash(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code))).ToLowerInvariant();

    public string Issue(int storeId, string actor)
    {
        var now = clock.GetUtcNow();
        foreach (var pair in _entries.Where(p => p.Value.ExpiresAt <= now).ToList())
            _entries.TryRemove(pair.Key, out _);

        var code = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        _entries[Hash(code)] = new Entry(new SupportAccessGrant(storeId, actor), now + Lifetime);
        return code;
    }

    /// <summary>Consome o código (uso único). Null quando não existe, já foi usado ou expirou.</summary>
    public SupportAccessGrant? Consume(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 128) return null;
        if (!_entries.TryRemove(Hash(code.Trim()), out var entry)) return null;
        return entry.ExpiresAt > clock.GetUtcNow() ? entry.Grant : null;
    }
}

/// <summary>Acesso de suporte do Dev ao painel de uma loja, sem digitar o login do lojista.</summary>
public interface ISupportAccessService
{
    Task<ServiceResult<SupportAccessIssued>> IssueAsync(Guid platformStoreId, string actor, CancellationToken ct = default);

    /// <summary>Troca o código por uma sessão de administrador da loja (null se inválido, expirado ou de outra loja).</summary>
    Task<LoginResponse?> ExchangeAsync(string? code, string? tenantSlug, CancellationToken ct = default);
}

public sealed class SupportAccessService(
    IServiceScopeFactory scopes,
    SupportAccessCodes codes,
    TenantResolverService tenantResolver,
    AuthService auth,
    ILogger<SupportAccessService> logger) : ISupportAccessService
{
    public async Task<ServiceResult<SupportAccessIssued>> IssueAsync(Guid platformStoreId, string actor, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetService<CatalogDbContext>();
        if (db is null)
            return ServiceResult<SupportAccessIssued>.Conflict("O acesso de suporte só está disponível com PostgreSQL.");

        var platform = await db.PlatformStores.AsNoTracking().FirstOrDefaultAsync(p => p.Id == platformStoreId, ct);
        if (platform is null) return ServiceResult<SupportAccessIssued>.NotFound(ServiceResultHttp.StoreNotFound);
        if (platform.StoreId is not int storeId)
            return ServiceResult<SupportAccessIssued>.Invalid("Esta loja ainda não tem painel (sem loja vinculada).");

        // stores tem RLS: lê com a própria loja no contexto (mesmo padrão da exclusão definitiva).
        using var tenantScope = scopes.CreateScope();
        tenantScope.ServiceProvider.GetRequiredService<TenantContext>().SetStoreId(storeId);
        var tdb = tenantScope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var slug = (await tdb.Stores.AsNoTracking().Where(s => s.Id == storeId).Select(s => s.Slug).FirstOrDefaultAsync(ct))?.Trim();
        if (string.IsNullOrEmpty(slug))
            return ServiceResult<SupportAccessIssued>.Invalid("Esta loja não tem endereço (slug) para abrir o painel.");

        var code = codes.Issue(storeId, actor);
        return ServiceResult<SupportAccessIssued>.Ok(new SupportAccessIssued(code, storeId, slug, (int)SupportAccessCodes.Lifetime.TotalSeconds));
    }

    public async Task<LoginResponse?> ExchangeAsync(string? code, string? tenantSlug, CancellationToken ct = default)
    {
        var grant = codes.Consume(code);
        if (grant is null) return null;

        var tenant = await tenantResolver.ResolveAsync(tenantSlug, ct);
        if (tenant is null || tenant.StoreId != grant.StoreId)
        {
            logger.LogWarning("Acesso de suporte recusado: o código era de outra loja (pedido por {Actor}).", grant.Actor);
            return null;
        }
        return auth.IssueSupportSession(grant.StoreId, grant.Actor);
    }
}
