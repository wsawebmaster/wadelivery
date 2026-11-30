using Catalog.Api.Data;
using Catalog.Api.Platform;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Services;

/// <summary>Progresso do checklist "Complete sua loja" de uma loja (painel do lojista).</summary>
/// <param name="Enabled">false sem PostgreSQL (modo JSON) ou sem a tabela: o painel usa só o navegador.</param>
/// <param name="Confirmed">Etapas confirmadas à mão ("Já revisei", "Já fiz", "Manter assim"…).</param>
/// <param name="Done">Etapas concluídas na última vez que o painel enviou o progresso.</param>
/// <param name="FirstPending">Primeira etapa pendente na ordem do checklist (null = tudo feito).</param>
public sealed record OnboardingStateDto(
    bool Enabled,
    IReadOnlyList<string> Confirmed,
    IReadOnlyList<string> Done,
    int Total,
    string? FirstPending,
    DateTime? CompletedAt,
    DateTime? UpdatedAt);

public sealed record SaveOnboardingRequest(List<string>? Confirmed, List<string>? Done, int? Total);

/// <summary>Regras puras do progresso (sem banco): etapas conhecidas, ordem e normalização.</summary>
public static class OnboardingProgress
{
    /// <summary>Etapas na ordem do checklist do painel (apps/admin, onboardingItems).</summary>
    public static readonly IReadOnlyList<string> Steps =
        ["map", "delivery", "hours", "pix", "samples", "example", "photos", "logo", "alerts", "testorder", "share"];

    /// <summary>Etapas que o lojista confirma à mão (as demais o painel detecta sozinho).</summary>
    public static readonly IReadOnlySet<string> Confirmable =
        new HashSet<string>(["hours", "samples", "alerts", "testorder", "share"], StringComparer.Ordinal);

    public const int MaxTotal = 50;

    /// <summary>
    /// Limpa o que veio do navegador: só ids conhecidos (ids de uma versão mais nova do painel são
    /// ignorados, não recusados), sem repetição e na ordem do checklist. Total entre o número de
    /// etapas feitas e <see cref="MaxTotal"/>.
    /// </summary>
    public static (List<string> Confirmed, List<string> Done, int Total, string? FirstPending) Normalize(SaveOnboardingRequest body)
    {
        var done = Clean(body.Done, Steps);
        var confirmed = Clean(body.Confirmed, Steps).Where(Confirmable.Contains).ToList();
        var total = Math.Clamp(body.Total ?? Steps.Count, done.Count, MaxTotal);
        var firstPending = Steps.FirstOrDefault(s => !done.Contains(s));
        return (confirmed, done, total, firstPending);
    }

    public static string Join(IEnumerable<string> ids) => string.Join(',', ids);

    public static List<string> Split(string? csv) =>
        Clean((csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(), Steps);

    private static List<string> Clean(List<string>? ids, IReadOnlyList<string> known)
    {
        var set = new HashSet<string>(
            (ids ?? []).Select(i => (i ?? "").Trim().ToLowerInvariant()).Where(i => i.Length is > 0 and <= 40),
            StringComparer.Ordinal);
        return known.Where(set.Contains).ToList();
    }
}

/// <summary>
/// Lê e grava o progresso em store_onboarding (tabela aditiva, sem RLS, uma linha por loja). O painel
/// do lojista lê ao entrar e grava quando o progresso muda; o painel Dev agrega para ver em que
/// etapa os lojistas param. Sem banco: <see cref="OnboardingStateDto.Enabled"/> = false.
/// </summary>
public sealed class StoreOnboardingService(IServiceProvider services, TimeProvider time)
{
    private static OnboardingStateDto Disabled() => new(false, [], [], 0, null, null, null);

    public async Task<OnboardingStateDto> GetAsync(int storeId, CancellationToken ct = default)
    {
        var db = services.GetService<CatalogDbContext>();
        if (db is null) return Disabled();
        try
        {
            var row = await db.StoreOnboarding.AsNoTracking().FirstOrDefaultAsync(o => o.StoreId == storeId, ct);
            return row is null ? new(true, [], [], 0, null, null, null) : ToDto(row);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Disabled(); // tabela ainda não criada (boot parcial)
        }
    }

    public async Task<ServiceResult<OnboardingStateDto>> SaveAsync(int storeId, SaveOnboardingRequest body, CancellationToken ct = default)
    {
        if (storeId <= 0) return ServiceResult<OnboardingStateDto>.Invalid("Loja não identificada.");
        var db = services.GetService<CatalogDbContext>();
        if (db is null) return ServiceResult<OnboardingStateDto>.Ok(Disabled());

        var (confirmed, done, total, firstPending) = OnboardingProgress.Normalize(body);
        var now = time.GetUtcNow().UtcDateTime;
        try
        {
            var row = await db.StoreOnboarding.FirstOrDefaultAsync(o => o.StoreId == storeId, ct);
            if (row is null)
            {
                row = new StoreOnboardingEntity { StoreId = storeId };
                db.StoreOnboarding.Add(row);
            }
            row.ConfirmedSteps = OnboardingProgress.Join(confirmed);
            row.DoneSteps = OnboardingProgress.Join(done);
            row.TotalSteps = total;
            row.DoneCount = done.Count;
            row.FirstPendingStep = firstPending;
            // Guarda a primeira vez que terminou (não some se uma etapa voltar a ficar pendente).
            if (firstPending is null && row.CompletedAt is null) row.CompletedAt = now;
            row.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            return ServiceResult<OnboardingStateDto>.Ok(ToDto(row));
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not DbUpdateConcurrencyException)
        {
            return ServiceResult<OnboardingStateDto>.Ok(Disabled());
        }
    }

    /// <summary>Progresso de todas as lojas (painel Dev). Vazio sem banco ou sem a tabela.</summary>
    public async Task<Dictionary<int, StoreOnboardingEntity>> LoadAllAsync(CancellationToken ct = default)
    {
        var db = services.GetService<CatalogDbContext>();
        if (db is null) return [];
        try
        {
            return await db.StoreOnboarding.AsNoTracking().ToDictionaryAsync(o => o.StoreId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return [];
        }
    }

    private static OnboardingStateDto ToDto(StoreOnboardingEntity row) => new(
        true,
        OnboardingProgress.Split(row.ConfirmedSteps),
        OnboardingProgress.Split(row.DoneSteps),
        row.TotalSteps,
        row.FirstPendingStep,
        row.CompletedAt,
        row.UpdatedAt);
}
