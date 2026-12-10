using Catalog.Api.Models;

namespace Catalog.Api.Repositories;

/// <summary>Leitura das lojas da plataforma (lista, detalhe).</summary>
public interface IPlatformStoreReader
{
    Task<List<PlatformStoreDto>> ListAsync(CancellationToken ct = default);
    Task<PlatformStoreDto?> GetAsync(Guid id, CancellationToken ct = default);
}

/// <summary>Cadastro e dados das lojas (criar, editar, duplicar, segmento, logo e galeria).</summary>
public interface IPlatformStoreWriter
{
    Task<PlatformStoreDto> CreateAsync(UpsertPlatformStoreRequest request, CancellationToken ct = default);
    Task<PlatformStoreDto?> UpdateAsync(Guid id, UpsertPlatformStoreRequest request, CancellationToken ct = default);
    Task<PlatformStoreDto> DuplicateAsync(Guid id, CancellationToken ct = default);
    /// <summary>Exclusão lógica: marca a loja como inativa (mantém histórico e vínculos).</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken ct = default);
    Task<PlatformStoreDto?> SetSegmentAsync(Guid id, string segment, CancellationToken ct = default);
    /// <summary>"Cliente desde" informado pelo Dev; null volta à data do cadastro.</summary>
    Task<PlatformStoreDto?> SetClientSinceAsync(Guid id, DateOnly? clientSince, CancellationToken ct = default);
    Task<PlatformStoreDto?> SetLogoAsync(Guid id, string? logoUrl, CancellationToken ct = default);
    Task<PlatformStoreDto?> AddGalleryImageAsync(Guid id, GalleryImageDto image, CancellationToken ct = default);
    Task<PlatformStoreDto?> RemoveGalleryImageAsync(Guid id, string imageId, CancellationToken ct = default);
}

/// <summary>Persistência da cobrança (plano, pagamentos, bloqueio, rotina e lembretes).</summary>
public interface IPlatformBillingRepository
{
    Task<PlatformStoreDto?> RegisterPaymentAsync(Guid id, RegisterPlatformPaymentRequest request, CancellationToken ct = default);
    /// <summary>Estorna um pagamento (volta o vencimento). KeyNotFoundException: pagamento inexistente/já estornado.</summary>
    Task<PlatformStoreDto?> ReversePaymentAsync(Guid id, string paymentId, string? reason, CancellationToken ct = default);
    Task<PlatformStoreDto?> UpdateBillingAsync(Guid id, UpdatePlatformBillingRequest request, CancellationToken ct = default);
    /// <summary>Bloqueio/desbloqueio manual pelo painel da plataforma.</summary>
    Task<PlatformStoreDto?> SetBlockedAsync(Guid id, bool blocked, Services.BillingOptions options, CancellationToken ct = default);
    /// <summary>Aplica as regras de cobrança em todas as lojas (vencimento, bloqueio/desbloqueio). Retorna quantas mudaram.</summary>
    Task<int> EvaluateBillingAsync(DateTime nowUtc, Services.BillingOptions options, CancellationToken ct = default);
    /// <summary>Registra a data do último lembrete de cobrança.</summary>
    Task MarkReminderAsync(Guid id, DateTime when, CancellationToken ct = default);
    /// <summary>Aplica um plano do PlanCatalog (plano, mensalidade e vencimento) e limpa o pedido de upgrade.</summary>
    Task<PlatformStoreDto?> SetPlanAsync(Guid id, Services.StorePlan plan, DateTime nowUtc, CancellationToken ct = default);
    /// <summary>Registra (ou limpa, com null) o plano pago pedido pelo lojista.</summary>
    Task<PlatformStoreDto?> SetRequestedPlanAsync(Guid id, string? plan, DateTime? at, CancellationToken ct = default);
}

/// <summary>Atividade vinda das lojas (último acesso do dono, snapshot de estatísticas).</summary>
public interface IPlatformStoreActivityRepository
{
    /// <summary>Atualiza o último acesso da loja (login de usuário vinculado). No-op quando storeId é nulo.</summary>
    Task TouchLastAccessAsync(int? storeId, DateTime when, CancellationToken ct = default);
    /// <summary>Persiste o snapshot de estatísticas da loja (acessos ao cardápio + pedidos). No-op quando storeId é nulo.</summary>
    Task SaveStatsAsync(int? storeId, StoreStatsDto stats, CancellationToken ct = default);
}

/// <summary>
/// Repositório completo (uma implementação EF e uma JSON). Quem consome deve pedir só a
/// interface de que precisa (leitura, escrita, cobrança ou atividade); todas resolvem para
/// a mesma instância no contêiner de DI.
/// </summary>
public interface IPlatformStoreRepository
    : IPlatformStoreReader, IPlatformStoreWriter, IPlatformBillingRepository, IPlatformStoreActivityRepository
{
}
