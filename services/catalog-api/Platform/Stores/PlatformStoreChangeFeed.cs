using Catalog.Api.Data;
using Catalog.Api.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Catalog.Api.Platform.Stores;

/// <summary>Assinatura da lista de lojas: muda quando uma loja é criada, alterada, excluída ou acessada.</summary>
public sealed record PlatformStoresStampDto(string Stamp, int Count, DateTime? LastChangeAt);

public interface IPlatformStoreChangeFeed
{
    Task<PlatformStoresStampDto> GetStampAsync(CancellationToken ct = default);
}

/// <summary>
/// Consulta leve para o painel Dev atualizar a lista em tempo real (polling): lê só contagem e
/// datas máximas direto do banco, sem o cache da lista. Sem PostgreSQL (modo JSON), usa a lista.
/// </summary>
public sealed class PlatformStoreChangeFeed(IServiceProvider services, IPlatformStoreReader reader, IMemoryCache cache) : IPlatformStoreChangeFeed
{
    // Última assinatura vista pelo servidor: quando muda, a lista em cache é descartada. Assim o
    // painel nunca recebe uma lista em cache montada no meio de uma gravação (corrida que a
    // deixaria desatualizada até o fim do cache de 5 min).
    private static string? lastStamp;

    public async Task<PlatformStoresStampDto> GetStampAsync(CancellationToken ct = default)
    {
        var result = await ReadAsync(ct);
        if (!string.Equals(Interlocked.Exchange(ref lastStamp, result.Stamp), result.Stamp, StringComparison.Ordinal))
            cache.Remove(CatalogCacheKeys.PlatformStores);
        return result;
    }

    private async Task<PlatformStoresStampDto> ReadAsync(CancellationToken ct)
    {
        var db = services.GetService<CatalogDbContext>();
        if (db is not null)
        {
            var stats = await db.PlatformStores.AsNoTracking()
                .GroupBy(_ => 1)
                .Select(g => new
                {
                    Count = g.Count(),
                    Updated = g.Max(p => (DateTime?)p.UpdatedAt),
                    Created = g.Max(p => (DateTime?)p.CreatedAt),
                    Deleted = g.Max(p => p.DeletedAt),
                    Access = g.Max(p => p.LastAccessAt),
                })
                .FirstOrDefaultAsync(ct);
            return Build(stats?.Count ?? 0, stats?.Updated, stats?.Created, stats?.Deleted, stats?.Access);
        }

        var list = await reader.ListAsync(ct);
        return Build(
            list.Count,
            list.Count == 0 ? null : list.Max(p => p.UpdatedAt),
            list.Count == 0 ? null : list.Max(p => p.CreatedAt),
            null,
            list.Max(p => p.LastAccessAt));
    }

    public static PlatformStoresStampDto Build(int count, DateTime? updated, DateTime? created, DateTime? deleted, DateTime? access)
    {
        static long T(DateTime? d) => d?.Ticks ?? 0;
        var last = new[] { updated, created, deleted }.Where(d => d is not null).Max();
        return new PlatformStoresStampDto($"{count}-{T(updated)}-{T(created)}-{T(deleted)}-{T(access)}", count, last);
    }
}
