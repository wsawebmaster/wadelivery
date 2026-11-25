using Catalog.Api.Models;
using Catalog.Api.Platform;
using Catalog.Api.Platform.Billing;
using Catalog.Api.Platform.Stores;
using Catalog.Api.Repositories;
using Catalog.Api.Services;
using Microsoft.AspNetCore.Http;

namespace Catalog.Api.Tests;

/// <summary>Casos de uso da plataforma isolados com dublês (sem HTTP nem banco).</summary>
public class PlatformServicesTests
{
    private static readonly DateTime Now = new(2026, 11, 25, 15, 0, 0, DateTimeKind.Utc);
    private static readonly BillingOptions Options = new(BlockAfterDays: 5, TrialDays: 30, DefaultMonthlyFee: 100m, ManualUnblockGraceDays: 3);

    private sealed class FixedClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now);
    }

    private static PlatformStoreDto Store(Guid id, int? storeId = 7) => new(
        id, "Loja", null, null, null, null, null, null, null, null, null, null, null,
        100m, false, null, "pending", null, null, null, [], true, Now, Now, StoreId: storeId);

    /// <summary>Repositório falso: registra chamadas e devolve a loja conhecida.</summary>
    private sealed class FakeRepo(PlatformStoreDto? store) : IPlatformStoreReader, IPlatformBillingRepository
    {
        public List<string> Calls { get; } = [];
        public DateTime? EvaluatedAt { get; private set; }
        public DateTime? ReminderAt { get; private set; }
        public bool ThrowOnReverse { get; init; }

        private PlatformStoreDto? Hit(string call, Guid id)
        {
            Calls.Add(call);
            return store?.Id == id ? store : null;
        }

        public Task<List<PlatformStoreDto>> ListAsync(CancellationToken ct = default) => Task.FromResult(store is null ? new List<PlatformStoreDto>() : [store]);
        public Task<PlatformStoreDto?> GetAsync(Guid id, CancellationToken ct = default) => Task.FromResult(store?.Id == id ? store : null);
        public Task<PlatformStoreDto?> RegisterPaymentAsync(Guid id, RegisterPlatformPaymentRequest request, CancellationToken ct = default) => Task.FromResult(Hit("pay", id));
        public Task<PlatformStoreDto?> UpdateBillingAsync(Guid id, UpdatePlatformBillingRequest request, CancellationToken ct = default) => Task.FromResult(Hit("plan", id));
        public Task<PlatformStoreDto?> SetBlockedAsync(Guid id, bool blocked, BillingOptions options, CancellationToken ct = default) => Task.FromResult(Hit("block", id));
        public Task<PlatformStoreDto?> ReversePaymentAsync(Guid id, string paymentId, string? reason, CancellationToken ct = default) =>
            ThrowOnReverse ? throw new KeyNotFoundException("Pagamento não encontrado ou já estornado.") : Task.FromResult(Hit("reverse", id));

        public Task<int> EvaluateBillingAsync(DateTime nowUtc, BillingOptions options, CancellationToken ct = default)
        {
            Calls.Add("evaluate");
            EvaluatedAt = nowUtc;
            return Task.FromResult(1);
        }

        public Task MarkReminderAsync(Guid id, DateTime when, CancellationToken ct = default)
        {
            Calls.Add("reminder");
            ReminderAt = when;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAudit : IPlatformAuditLog
    {
        public List<(string Actor, string Action, Guid? Store)> Entries { get; } = [];

        public Task LogAsync(string actor, string action, Guid? platformStoreId, int? storeId, object? details = null, CancellationToken ct = default, DateTime? at = null)
        {
            Entries.Add((actor, action, platformStoreId));
            return Task.CompletedTask;
        }
    }

    private static (PlatformBillingService Service, FakeRepo Repo, FakeAudit Audit) Billing(PlatformStoreDto? store, bool throwOnReverse = false)
    {
        var repo = new FakeRepo(store) { ThrowOnReverse = throwOnReverse };
        var audit = new FakeAudit();
        return (new PlatformBillingService(repo, repo, Options, new FixedClock(Now), audit), repo, audit);
    }

    [Fact]
    public async Task Invalid_payment_is_rejected_before_touching_the_repository()
    {
        var id = Guid.NewGuid();
        var (service, repo, _) = Billing(Store(id));

        var result = await service.RegisterPaymentAsync(id, new RegisterPlatformPaymentRequest { Months = 99 });

        Assert.Equal(ServiceStatus.Invalid, result.Status);
        Assert.Empty(repo.Calls);
    }

    [Fact]
    public async Task Payment_changes_store_then_reevaluates_with_injected_clock()
    {
        var id = Guid.NewGuid();
        var (service, repo, _) = Billing(Store(id));

        var result = await service.RegisterPaymentAsync(id, new RegisterPlatformPaymentRequest { Months = 3 });

        Assert.Equal(ServiceStatus.Ok, result.Status);
        Assert.Equal(id, result.Value!.Id);
        Assert.Equal(["pay", "evaluate"], repo.Calls);
        Assert.Equal(Now, repo.EvaluatedAt);
    }

    [Fact]
    public async Task Unknown_store_returns_not_found_without_evaluating()
    {
        var (service, repo, _) = Billing(Store(Guid.NewGuid()));

        var result = await service.UpdatePlanAsync(Guid.NewGuid(), new UpdatePlatformBillingRequest { MonthlyFee = 50 });

        Assert.Equal(ServiceStatus.NotFound, result.Status);
        Assert.DoesNotContain("evaluate", repo.Calls);
    }

    [Fact]
    public async Task Reverse_of_unknown_payment_becomes_not_found()
    {
        var id = Guid.NewGuid();
        var (service, _, _) = Billing(Store(id), throwOnReverse: true);

        var result = await service.ReversePaymentAsync(id, "x", new ReversePlatformPaymentRequest());

        Assert.Equal(ServiceStatus.NotFound, result.Status);
        Assert.Contains("estornado", result.Error);
    }

    [Fact]
    public async Task Reminder_is_audited_and_marked_with_clock_time()
    {
        var id = Guid.NewGuid();
        var (service, repo, audit) = Billing(Store(id));

        var result = await service.RecordReminderAsync(id, "dev", new string('x', 400));

        Assert.Equal(ServiceStatus.NoContent, result.Status);
        Assert.Equal(("dev", PlatformBillingService.ReminderAction, (Guid?)id), Assert.Single(audit.Entries));
        Assert.Equal(Now, repo.ReminderAt);
    }

    [Fact]
    public async Task Store_notice_is_untracked_for_unknown_tenant()
    {
        var (service, _, _) = Billing(Store(Guid.NewGuid(), storeId: 7));
        var notice = await service.GetStoreNoticeAsync(99);
        Assert.False((bool)notice.GetType().GetProperty("tracked")!.GetValue(notice)!);
    }

    [Fact]
    public void Store_list_filter_searches_fields_and_matches_exact_filters()
    {
        var a = Store(Guid.NewGuid()) with { Name = "Pizzaria Bella", City = "Ribeirão Preto", Segment = "pizzaria", Status = "active" };
        var b = Store(Guid.NewGuid()) with { Name = "Burger", ContactName = "Bella Souza", City = "Franca", Segment = "lanchonete", Status = "setup" };

        Assert.Equal(2, PlatformStoreService.Filter([a, b], new PlatformStoreQuery("bella", null, null, null, null)).Count());
        Assert.Equal([b], PlatformStoreService.Filter([a, b], new PlatformStoreQuery(null, "SETUP", null, null, null)));
        Assert.Equal([a], PlatformStoreService.Filter([a, b], new PlatformStoreQuery(null, null, "ribeirão preto", null, "Pizzaria")));
    }

    [Fact]
    public void Service_results_map_to_http_status()
    {
        Assert.IsAssignableFrom<IResult>(ServiceResult<int>.Invalid("x").ToHttp());
        Assert.Equal(404, (ServiceResult<int>.NotFound("x").ToHttp() as IStatusCodeHttpResult)?.StatusCode);
        Assert.Equal(409, (ServiceResult<int>.Conflict("x").ToHttp() as IStatusCodeHttpResult)?.StatusCode);
        Assert.Equal(201, (ServiceResult<int>.Created(1, "/x").ToHttp() as IStatusCodeHttpResult)?.StatusCode);
    }
}
