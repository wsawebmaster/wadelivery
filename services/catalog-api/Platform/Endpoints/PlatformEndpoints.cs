using System.Security.Claims;
using Catalog.Api.Models;
using Catalog.Api.Platform.Billing;
using Catalog.Api.Platform.Media;
using Catalog.Api.Platform.Prospects;
using Catalog.Api.Platform.Settings;
using Catalog.Api.Platform.Stores;
using Catalog.Api.Services;

namespace Catalog.Api.Platform.Endpoints;

/// <summary>
/// Rotas do painel da plataforma (/api/v1/admin/platform-stores, perfil Dev). Cada grupo de
/// assunto fica num método próprio; os handlers só traduzem HTTP ↔ casos de uso.
/// </summary>
public static class PlatformEndpoints
{
    public const string Prefix = "/admin/platform-stores";

    public static RouteGroupBuilder MapPlatformStoreEndpoints(this IEndpointRouteBuilder api)
    {
        var platform = api.MapGroup(Prefix).RequireAuthorization("PlatformDev");
        // Auditoria das alterações feitas pela plataforma (uma regra para todas as rotas do grupo).
        platform.AddEndpointFilter(PlatformAuditFilter.InvokeAsync);

        MapStores(platform);
        MapBilling(platform);
        MapActivity(platform);
        MapMedia(platform);
        MapUsers(platform);
        MapProspects(platform);
        MapReferrals(platform);
        return platform;
    }

    /// <summary>"Indique e ganhe": quem indicou a loja, lojas indicadas e o crédito de 1 mês grátis.</summary>
    private static void MapReferrals(RouteGroupBuilder platform)
    {
        platform.MapGet("/{id:guid}/referrals", async (Guid id, ReferralService referrals, CancellationToken ct) =>
            (await referrals.GetForPlatformAsync(id, ct)).ToHttp());

        platform.MapPost("/{id:guid}/referrals/{referredId:guid}/reward", async (Guid id, Guid referredId, ClaimsPrincipal user, ReferralService referrals, CancellationToken ct) =>
            (await referrals.RewardAsync(id, referredId, PlatformAuditService.ActorOf(user), ct)).ToHttp());
    }

    /// <summary>Prospecção: possíveis clientes (leads), busca gratuita no OpenStreetMap e cadência de contatos.</summary>
    private static void MapProspects(RouteGroupBuilder platform)
    {
        platform.MapGet("/prospects", async (IProspectService prospects, CancellationToken ct) =>
            (await prospects.ListAsync(ct)).ToHttp());

        platform.MapPost("/prospects", async (UpsertProspectRequest body, IProspectService prospects, CancellationToken ct) =>
            (await prospects.CreateAsync(body, ct)).ToHttp());

        platform.MapPatch("/prospects/{prospectId:guid}", async (Guid prospectId, UpsertProspectRequest body, IProspectService prospects, CancellationToken ct) =>
            (await prospects.UpdateAsync(prospectId, body, ct)).ToHttp());

        platform.MapDelete("/prospects/{prospectId:guid}", async (Guid prospectId, IProspectService prospects, CancellationToken ct) =>
            (await prospects.DeleteAsync(prospectId, ct)).ToHttp());

        // Contato feito agora (abriu o WhatsApp/Instagram): conta o toque e agenda o próximo pela cadência.
        platform.MapPost("/prospects/{prospectId:guid}/touch", async (Guid prospectId, TouchProspectRequest? body, IProspectService prospects, CancellationToken ct) =>
            (await prospects.TouchAsync(prospectId, body?.Channel, body?.Message, body?.Angle, ct)).ToHttp());

        platform.MapGet("/prospects/{prospectId:guid}/history", async (Guid prospectId, IProspectService prospects, CancellationToken ct) =>
            (await prospects.HistoryAsync(prospectId, ct)).ToHttp());

        platform.MapPost("/prospects/{prospectId:guid}/notes", async (Guid prospectId, ProspectNoteRequest body, IProspectService prospects, CancellationToken ct) =>
            (await prospects.AddNoteAsync(prospectId, body, ct)).ToHttp());

        platform.MapGet("/prospects/history", async (int? days, IProspectService prospects, CancellationToken ct) =>
            (await prospects.AllHistoryAsync(days, ct)).ToHttp());

        platform.MapPost("/prospects/{prospectId:guid}/refresh", async (Guid prospectId, IProspectService prospects, CancellationToken ct) =>
            (await prospects.RefreshAsync(prospectId, ct)).ToHttp());

        // Localiza leads sem posição (uma rodada por chamada) para ordenar por distância.
        platform.MapPost("/prospects/locate", async (bool? retryFailed, IProspectService prospects, CancellationToken ct) =>
            (await prospects.LocateAsync(retryFailed == true, ct)).ToHttp());

        // Leads do mapa com segmento diferente do que o OpenStreetMap indica (só leitura; a troca é por PATCH).
        platform.MapGet("/prospects/segment-suggestions", async (IProspectService prospects, CancellationToken ct) =>
            (await prospects.SegmentSuggestionsAsync(ct)).ToHttp());

        platform.MapGet("/prospects/search/status", (IProspectService prospects) =>
            Results.Ok(prospects.SearchStatus()));

        platform.MapGet("/prospects/search", async (string? q, string? city, string? segment, IProspectService prospects, CancellationToken ct) =>
            (await prospects.SearchAsync(q, city, segment, ct)).ToHttp());

        platform.MapPost("/prospects/import", async (ImportProspectsRequest body, IProspectService prospects, CancellationToken ct) =>
            (await prospects.ImportAsync(body, ct)).ToHttp());
    }

    /// <summary>Cadastro: lista, detalhe, criar, editar, excluir, duplicar e segmento.</summary>
    private static void MapStores(RouteGroupBuilder platform)
    {
        platform.MapGet("/", async (IPlatformStoreService stores, string? search, string? status, string? city, string? plan, string? segment, CancellationToken ct) =>
            Results.Ok(await stores.ListAsync(new PlatformStoreQuery(search, status, city, plan, segment), ct)));

        // Atualização em tempo real do painel: assinatura leve (contagem + datas), sem o cache da lista.
        platform.MapGet("/changes", async (IPlatformStoreChangeFeed feed, CancellationToken ct) =>
            Results.Ok(await feed.GetStampAsync(ct)));

        platform.MapGet("/{id:guid}", async (Guid id, IPlatformStoreService stores, CancellationToken ct) =>
            (await stores.GetAsync(id, ct)).ToHttp());

        platform.MapPost("/", async (UpsertPlatformStoreRequest body, IPlatformStoreService stores, CancellationToken ct) =>
            (await stores.CreateAsync(body, ct)).ToHttp());

        // Loja completa pelo Dev: mesmo provisionamento do /criar-loja, sem CAPTCHA/cota (Platform/Stores/DevStoreCreation).
        platform.MapPost("/provision", (DevCreateStoreRequest body, IServiceProvider services, CancellationToken ct) =>
            DevStoreCreation.CreateAsync(body, services, ct));

        platform.MapPut("/{id:guid}", async (Guid id, UpsertPlatformStoreRequest body, IPlatformStoreService stores, CancellationToken ct) =>
            (await stores.UpdateAsync(id, body, ct)).ToHttp());

        platform.MapDelete("/{id:guid}", async (Guid id, IPlatformStoreService stores, CancellationToken ct) =>
            (await stores.DeleteAsync(id, ct)).ToHttp());

        // Exclusão definitiva (loja já excluída/desativada, nunca a protegida; nome digitado).
        platform.MapPost("/{id:guid}/purge", async (Guid id, PurgeStoreRequest? body, IStorePurgeService purge, CancellationToken ct) =>
            (await purge.PurgeAsync(id, body?.ConfirmName, ct)).ToHttp());

        // Acesso de suporte: código de uso único (60 s) para abrir /{slug}/admin como administrador da loja.
        platform.MapPost("/{id:guid}/support-access", async (Guid id, ClaimsPrincipal user, ISupportAccessService support, CancellationToken ct) =>
            (await support.IssueAsync(id, PlatformAuditService.ActorOf(user), ct)).ToHttp());

        platform.MapPost("/{id:guid}/duplicate", async (Guid id, UpsertPlatformStoreRequest? body, IPlatformStoreService stores, CancellationToken ct) =>
            (await stores.DuplicateAsync(id, body, ct)).ToHttp());

        // "Cliente desde" (lista e página da loja), separado dos dados cadastrais: só esta data, sem validar o resto.
        platform.MapPatch("/{id:guid}/client-since", async (Guid id, SetClientSinceRequest body, Catalog.Api.Repositories.IPlatformStoreWriter writer, TimeProvider clock, CancellationToken ct) =>
        {
            var today = PlanCatalog.TodaySaoPaulo(clock.GetUtcNow().UtcDateTime);
            var error = CatalogInputValidation.ValidateClientSince(body.ClientSince ?? "", today);
            if (error is not null) return Results.BadRequest(new { message = error });
            var updated = await writer.SetClientSinceAsync(id, CatalogInputValidation.ParseClientSince(body.ClientSince), ct);
            return updated is null ? Results.NotFound(new { message = "Loja não encontrada." }) : Results.Ok(updated);
        });

        platform.MapPatch("/{id:guid}/segment", async (Guid id, SetPlatformSegmentRequest body, IPlatformStoreService stores, CancellationToken ct) =>
            (await stores.ChangeSegmentAsync(id, body, ct)).ToHttp());

        // Aparência do cardápio (modelo de card dos produtos), a mesma do painel do lojista.
        platform.MapGet("/{id:guid}/appearance", async (Guid id, IStoreAppearanceService appearance, CancellationToken ct) =>
            (await appearance.GetAsync(id, ct)).ToHttp());

        platform.MapPatch("/{id:guid}/appearance", async (Guid id, UpdateStoreAppearanceRequest body, IStoreAppearanceService appearance, CancellationToken ct) =>
            (await appearance.UpdateAsync(id, body, ct)).ToHttp());
    }

    /// <summary>Cobrança: plano, pagamentos, estorno, bloqueio e rotina manual.</summary>
    private static void MapBilling(RouteGroupBuilder platform)
    {
        // Plano por volume (PlanCatalog): aplica mensalidade/vencimento do plano e limpa o pedido de upgrade.
        platform.MapPatch("/{id:guid}/plan", async (Guid id, SetPlatformPlanRequest body, ClaimsPrincipal user, IPlatformBillingService billing, CancellationToken ct) =>
            (await billing.ChangePlanAsync(id, body.Plan, PlatformAuditService.ActorOf(user), ct)).ToHttp());

        platform.MapPost("/{id:guid}/payments", async (Guid id, RegisterPlatformPaymentRequest body, IPlatformBillingService billing, CancellationToken ct) =>
            (await billing.RegisterPaymentAsync(id, body, ct)).ToHttp());

        // Estorno de pagamento lançado por engano: o lançamento fica no histórico e o vencimento volta.
        platform.MapPost("/{id:guid}/payments/{paymentId}/reverse", async (Guid id, string paymentId, ReversePlatformPaymentRequest body, IPlatformBillingService billing, CancellationToken ct) =>
            (await billing.ReversePaymentAsync(id, paymentId, body, ct)).ToHttp());

        // Mensalidade, ciclo, dia fixo, desconto, reajuste, cortesia/teste grátis e vencimento.
        platform.MapPatch("/{id:guid}/billing", async (Guid id, UpdatePlatformBillingRequest body, IPlatformBillingService billing, CancellationToken ct) =>
            (await billing.UpdatePlanAsync(id, body, ct)).ToHttp());

        // Bloqueio/desbloqueio manual (o mesmo bloqueio usado pela inadimplência).
        platform.MapPost("/{id:guid}/block", async (Guid id, SetPlatformStoreBlockedRequest body, IPlatformBillingService billing, CancellationToken ct) =>
            (await billing.SetBlockedAsync(id, body.Blocked, ct)).ToHttp());

        // Reavalia a cobrança de todas as lojas agora (além da execução periódica).
        platform.MapPost("/billing/run", async (IPlatformBillingService billing, CancellationToken ct) =>
            Results.Ok(new { changed = await billing.EvaluateAllAsync(ct) }));

        // Padrões das lojas novas (teste grátis e mensalidade); não alteram lojas existentes.
        platform.MapGet("/billing-defaults", async (IBillingDefaultsService defaults, CancellationToken ct) =>
            Results.Ok(await defaults.GetAsync(ct)));
        platform.MapPut("/billing-defaults", async (UpdateBillingDefaultsRequest body, IBillingDefaultsService defaults, CancellationToken ct) =>
            (await defaults.UpdateAsync(body, ct)).ToHttp());

        // Temas sazonais da landing (Natal): liga/desliga sem novo deploy; null volta ao automático pela data.
        platform.MapGet("/site-seasonal", async (ISiteSeasonalService seasonal, CancellationToken ct) =>
            Results.Ok(await seasonal.GetAsync(ct)));
        platform.MapPut("/site-seasonal", async (UpdateSiteSeasonalRequest body, ISiteSeasonalService seasonal, CancellationToken ct) =>
            (await seasonal.UpdateAsync(body, ct)).ToHttp());
    }

    /// <summary>Atividade: visão consolidada, histórico, lembretes e limpeza de lojas abandonadas.</summary>
    private static void MapActivity(RouteGroupBuilder platform)
    {
        platform.MapGet("/overview", async (PlatformOverviewService overview, CancellationToken ct) =>
            Results.Ok(await overview.GetAsync(ct)));

        // Pedidos (sem cancelados) por loja no período escolhido na lista: dias de São Paulo, inclusive.
        platform.MapGet("/order-counts", async (string? from, string? to, PlatformOverviewService overview, TimeProvider clock, CancellationToken ct) =>
        {
            var today = PlanCatalog.TodaySaoPaulo(clock.GetUtcNow().UtcDateTime);
            var error = OrderCountRange.Parse(from, to, today, out var start, out var end);
            return error is not null
                ? Results.BadRequest(new { message = error })
                : Results.Ok(await overview.GetOrderCountsAsync(start, end, ct));
        });

        platform.MapGet("/audit", async (int? limit, PlatformAuditService audit, CancellationToken ct) =>
            Results.Ok(await audit.ListAsync(null, limit ?? 100, ct)));

        platform.MapGet("/{id:guid}/audit", async (Guid id, int? limit, PlatformAuditService audit, CancellationToken ct) =>
            Results.Ok(await audit.ListAsync(id, limit ?? 50, ct)));

        // Registro de ação feita fora da API (hoje: lembrete de cobrança aberto no WhatsApp).
        platform.MapPost("/{id:guid}/audit", async (Guid id, PlatformAuditNoteRequest body, ClaimsPrincipal user, IPlatformBillingService billing, CancellationToken ct) =>
            body.Action != PlatformBillingService.ReminderAction
                ? Results.BadRequest(new { error = "Ação não permitida." })
                : (await billing.RecordReminderAsync(id, PlatformAuditService.ActorOf(user), body.Note, ct)).ToHttp());

        // Expira agora as lojas de teste abandonadas (além da execução periódica; só PostgreSQL).
        platform.MapPost("/cleanup/run", async (IServiceProvider sp, TimeProvider clock, CancellationToken ct) =>
        {
            var cleanup = sp.GetService<StoreCleanupService>();
            if (cleanup is null) return Results.Ok(new { abandoned = 0, purged = 0 });
            var result = await cleanup.RunAsync(clock.GetUtcNow().UtcDateTime, ct);
            return Results.Ok(new { abandoned = result.Abandoned, purged = result.Purged });
        });
    }

    /// <summary>Logo e galeria de imagens da loja.</summary>
    private static void MapMedia(RouteGroupBuilder platform)
    {
        platform.MapPost("/{id:guid}/logo", async (Guid id, HttpRequest request, IPlatformMediaService media, CancellationToken ct) =>
        {
            if (!request.HasFormContentType) return Results.BadRequest(new { error = "multipart/form-data esperado." });
            var form = await request.ReadFormAsync(ct);
            return (await media.SetLogoAsync(id, form.Files.GetFile("file"), ct)).ToHttp();
        });

        platform.MapPost("/{id:guid}/gallery", async (Guid id, HttpRequest request, IPlatformMediaService media, CancellationToken ct) =>
        {
            if (!request.HasFormContentType) return Results.BadRequest(new { error = "multipart/form-data esperado." });
            var form = await request.ReadFormAsync(ct);
            return (await media.AddGalleryImageAsync(id, form.Files.GetFile("file"), form["title"].ToString(), form["type"].ToString(), ct)).ToHttp();
        });

        platform.MapDelete("/{id:guid}/gallery/{imageId}", async (Guid id, string imageId, IPlatformMediaService media, CancellationToken ct) =>
            (await media.RemoveGalleryImageAsync(id, imageId, ct)).ToHttp());
    }

    /// <summary>Usuários da loja (acesso ao painel do lojista).</summary>
    private static void MapUsers(RouteGroupBuilder platform)
    {
        platform.MapGet("/{id:guid}/users", async (Guid id, IPlatformStoreUserService users, CancellationToken ct) =>
            (await users.ListAsync(id, ct)).ToHttp());

        platform.MapPost("/{id:guid}/users", async (Guid id, CreateStoreUserRequest body, IPlatformStoreUserService users, CancellationToken ct) =>
            (await users.CreateAsync(id, body, ct)).ToHttp());

        platform.MapPost("/{id:guid}/users/{userId:int}/reset-password", async (Guid id, int userId, ResetStoreUserPasswordRequest body, IPlatformStoreUserService users, CancellationToken ct) =>
            (await users.ResetPasswordAsync(id, userId, body.Password, ct)).ToHttp());

        platform.MapDelete("/{id:guid}/users/{userId:int}", async (Guid id, int userId, IPlatformStoreUserService users, CancellationToken ct) =>
            (await users.DeleteAsync(id, userId, ct)).ToHttp());
    }
}
