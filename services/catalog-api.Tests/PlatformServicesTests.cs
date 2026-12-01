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
        public UpdatePlatformBillingRequest? LastBillingUpdate { get; private set; }
        public Task<PlatformStoreDto?> UpdateBillingAsync(Guid id, UpdatePlatformBillingRequest request, CancellationToken ct = default)
        {
            LastBillingUpdate = request;
            return Task.FromResult(Hit("plan", id));
        }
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

        public StorePlan? AppliedPlan { get; private set; }
        public string? RequestedPlan { get; private set; }

        public Task<PlatformStoreDto?> SetPlanAsync(Guid id, StorePlan plan, DateTime nowUtc, CancellationToken ct = default)
        {
            AppliedPlan = plan;
            return Task.FromResult(Hit("set-plan", id));
        }

        public Task<PlatformStoreDto?> SetRequestedPlanAsync(Guid id, string? plan, DateTime? at, CancellationToken ct = default)
        {
            RequestedPlan = plan;
            var hit = Hit("request-plan", id);
            return Task.FromResult(hit is null ? null : hit with { RequestedPlan = plan, RequestedPlanAt = at });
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

    /// <summary>Contador de pedidos falso: devolve sempre o mesmo número e guarda o intervalo pedido.</summary>
    private sealed class FakeCounter(long? count) : IStoreOrderCounter
    {
        public List<(int Store, DateTime From, DateTime To)> Calls { get; } = [];
        public Task<long?> CountStoreOrdersInRangeAsync(int storeId, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
        {
            Calls.Add((storeId, fromUtc, toUtc));
            return Task.FromResult(count);
        }
    }

    private static (PlatformBillingService Service, FakeRepo Repo, FakeAudit Audit) Billing(PlatformStoreDto? store, bool throwOnReverse = false, IStoreOrderCounter? counter = null)
    {
        var repo = new FakeRepo(store) { ThrowOnReverse = throwOnReverse };
        var audit = new FakeAudit();
        return (new PlatformBillingService(repo, repo, Options, new FixedClock(Now), audit, counter), repo, audit);
    }

    private static PlatformStoreDto Trial(Guid id, DateTime until) =>
        Store(id) with { Plan = "starter", Courtesy = true, CourtesyUntil = until, PaymentStatus = "courtesy" };

    [Fact]
    public async Task Thirty_trial_orders_end_the_trial_now_and_audit_it()
    {
        var id = Guid.NewGuid();
        var until = Now.AddDays(9);
        var counter = new FakeCounter(30);
        var (service, repo, audit) = Billing(Trial(id, until), counter: counter);

        await service.EvaluateAllAsync();

        Assert.Equal(Now, repo.LastBillingUpdate?.CourtesyUntil);
        Assert.Equal(["plan", "evaluate"], repo.Calls);
        Assert.Equal((7, Now.AddDays(-6), Now), Assert.Single(counter.Calls));
        Assert.Equal(("sistema", PlatformBillingService.TrialOrdersAction, (Guid?)id), Assert.Single(audit.Entries));
    }

    [Fact]
    public async Task Trial_below_thirty_orders_or_without_counter_keeps_running()
    {
        var id = Guid.NewGuid();
        var (service, repo, audit) = Billing(Trial(id, Now.AddDays(9)), counter: new FakeCounter(29));
        await service.EvaluateAllAsync();
        Assert.Null(repo.LastBillingUpdate);
        Assert.Empty(audit.Entries);

        var (noCounter, repo2, _) = Billing(Trial(id, Now.AddDays(9)));
        await noCounter.EvaluateAllAsync();
        Assert.Equal(["evaluate"], repo2.Calls);
    }

    [Fact]
    public async Task Protected_store_trial_is_never_ended_by_orders()
    {
        var (service, repo, _) = Billing(Trial(Guid.NewGuid(), Now.AddDays(9)) with { StoreId = 1 }, counter: new FakeCounter(500));
        await service.EvaluateAllAsync();
        Assert.Null(repo.LastBillingUpdate);
    }

    [Fact]
    public async Task Store_notice_reports_trial_usage_and_deadline()
    {
        var (service, _, _) = Billing(Trial(Guid.NewGuid(), Now.AddDays(9).AddHours(-3)), counter: new FakeCounter(12));

        var notice = await service.GetStoreNoticeAsync(7);

        Assert.True((bool)Prop(notice, "trial")!);
        Assert.Equal(12L, Prop(notice, "planOrders"));
        Assert.Equal(30, Prop(notice, "orderLimit"));
        Assert.Equal(9, Prop(notice, "trialDaysLeft"));
        Assert.Equal("Essencial", Prop(notice, "afterTrialPlanName"));
    }

    [Fact]
    public async Task Store_notice_ends_trial_when_thirtieth_order_arrives()
    {
        var (service, repo, audit) = Billing(Trial(Guid.NewGuid(), Now.AddDays(9)), counter: new FakeCounter(31));

        await service.GetStoreNoticeAsync(7);

        Assert.Equal(Now, repo.LastBillingUpdate?.CourtesyUntil);
        Assert.Contains("evaluate", repo.Calls);
        Assert.Single(audit.Entries);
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
    public async Task Change_plan_rejects_unknown_plan_without_touching_the_repository()
    {
        var id = Guid.NewGuid();
        var (service, repo, audit) = Billing(Store(id));

        var result = await service.ChangePlanAsync(id, "gold", "dev");

        Assert.Equal(ServiceStatus.Invalid, result.Status);
        Assert.Empty(repo.Calls);
        Assert.Empty(audit.Entries);
    }

    [Fact]
    public async Task Change_plan_applies_catalog_plan_reevaluates_and_audits()
    {
        var id = Guid.NewGuid();
        var (service, repo, audit) = Billing(Store(id) with { Plan = "starter", RequestedPlan = "crescimento" });

        var result = await service.ChangePlanAsync(id, "Crescimento", "dev");

        Assert.Equal(ServiceStatus.Ok, result.Status);
        Assert.Equal("crescimento", repo.AppliedPlan?.Id);
        Assert.Equal(150m, repo.AppliedPlan?.MonthlyFee);
        Assert.Equal(["set-plan", "evaluate"], repo.Calls);
        Assert.Equal(("dev", PlatformBillingService.PlanChangeAction, (Guid?)id), Assert.Single(audit.Entries));
    }

    [Theory]
    [InlineData("starter")]
    [InlineData("gold")]
    [InlineData(null)]
    public async Task Plan_request_accepts_only_paid_plans(string? plan)
    {
        var (service, repo, audit) = Billing(Store(Guid.NewGuid()) with { Plan = "starter" });

        var result = await service.RequestPlanAsync(7, plan, "dono");

        Assert.Equal(ServiceStatus.Invalid, result.Status);
        Assert.Null(repo.RequestedPlan);
        Assert.Empty(audit.Entries);
    }

    [Fact]
    public async Task Plan_request_rejects_current_plan_and_records_new_one()
    {
        var id = Guid.NewGuid();
        var (service, repo, audit) = Billing(Store(id) with { Plan = "essencial" });

        Assert.Equal(ServiceStatus.Invalid, (await service.RequestPlanAsync(7, "essencial", "dono")).Status);

        var result = await service.RequestPlanAsync(7, "pro", "dono");

        Assert.Equal(ServiceStatus.Ok, result.Status);
        Assert.Equal("pro", repo.RequestedPlan);
        Assert.Equal(Now, result.Value!.RequestedPlanAt);
        Assert.Equal(("dono", PlatformBillingService.PlanRequestAction, (Guid?)id), Assert.Single(audit.Entries));
    }

    [Fact]
    public async Task Plan_request_for_unknown_tenant_is_not_found()
    {
        var (service, _, _) = Billing(Store(Guid.NewGuid(), storeId: 7));
        Assert.Equal(ServiceStatus.NotFound, (await service.RequestPlanAsync(99, "pro", "dono")).Status);
    }

    private static object? Prop(object o, string name) => o.GetType().GetProperty(name)!.GetValue(o);

    [Fact]
    public async Task Store_notice_reports_plan_usage_and_limit()
    {
        var (service, _, _) = Billing(Store(Guid.NewGuid()) with { Plan = "starter", RequestedPlan = "crescimento" });

        var notice = await service.GetStoreNoticeAsync(7, ordersThisMonth: 24);

        Assert.Equal("Teste Grátis", Prop(notice, "planName"));
        Assert.Equal(30, Prop(notice, "orderLimit"));
        Assert.Equal(24L, Prop(notice, "ordersThisMonth"));
        Assert.Equal("Crescimento", Prop(notice, "requestedPlanName"));
        Assert.NotNull(Prop(notice, "plans"));
    }

    [Fact]
    public async Task Store_notice_has_no_limit_for_protected_store()
    {
        var (service, _, _) = Billing(Store(Guid.NewGuid(), storeId: 1) with { Plan = "starter" });

        var notice = await service.GetStoreNoticeAsync(1, ordersThisMonth: 500);

        Assert.Null(Prop(notice, "orderLimit"));
        Assert.Null(Prop(notice, "planName"));
        Assert.Null(Prop(notice, "plans"));
    }

    [Fact]
    public async Task Protected_store_on_a_catalog_plan_sees_plan_like_the_others()
    {
        // Fabin no Crescimento (cobrada como as demais): vê plano, limite e a tabela; teste grátis nunca.
        var (service, _, _) = Billing(Store(Guid.NewGuid(), storeId: 1) with { Plan = "crescimento", MonthlyFee = 150m });

        var notice = await service.GetStoreNoticeAsync(1, ordersThisMonth: 120);

        Assert.Equal("Crescimento", Prop(notice, "planName"));
        Assert.Equal(200, Prop(notice, "orderLimit"));
        Assert.NotNull(Prop(notice, "plans"));
        Assert.Equal(false, Prop(notice, "trial"));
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
