using Catalog.Api.Models;
using Catalog.Api.Repositories;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Catalog.Api.Services;

/// <summary>
/// Filtro do grupo /admin/platform-stores: depois de cada alteração bem-sucedida grava a ação
/// na auditoria (quem, o quê, em qual loja). Leituras e rotinas manuais (billing/run, cleanup/run,
/// que auditam cada loja afetada) ficam de fora. Senhas nunca entram nos detalhes.
/// </summary>
public static class PlatformAuditFilter
{
    public static async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var http = ctx.HttpContext;
        var method = http.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
            return await next(ctx);

        var pattern = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "";
        var route = pattern[(pattern.IndexOf("/platform-stores", StringComparison.Ordinal) + "/platform-stores".Length)..];
        Guid? id = http.Request.RouteValues.TryGetValue("id", out var raw) && Guid.TryParse(raw?.ToString(), out var g) ? g : null;

        // Exclusão: guarda o nome antes (depois o registro não existe mais).
        PlatformStoreDto? before = null;
        if (id is not null && ((HttpMethods.IsDelete(method) && route == "/{id:guid}") || (HttpMethods.IsPost(method) && route == "/{id:guid}/purge")))
            before = await http.RequestServices.GetRequiredService<IPlatformStoreReader>().GetAsync(id.Value, http.RequestAborted);

        var startedAt = DateTime.UtcNow;
        var result = await next(ctx);

        var status = result is IStatusCodeHttpResult sc ? sc.StatusCode ?? 200 : http.Response.StatusCode;
        if (status is < 200 or >= 300) return result;

        // Alteração bem-sucedida: a visão consolidada (dashboard/lista) é recalculada.
        http.RequestServices.GetService<PlatformOverviewService>()?.Invalidate();

        var value = (result as IValueHttpResult)?.Value;
        var store = value as PlatformStoreDto ?? Prop(value, "store") as PlatformStoreDto;
        id ??= store?.Id;

        var (action, details) = Describe(method, route, ctx.Arguments, http, value, before);
        if (action is null) return result;

        var audit = http.RequestServices.GetRequiredService<PlatformAuditService>();
        await audit.LogAsync(PlatformAuditService.ActorOf(http.User), action, id, store?.StoreId ?? before?.StoreId, details, http.RequestAborted, startedAt);
        return result;
    }

    private static string? Route(HttpContext http, string name) =>
        http.Request.RouteValues.TryGetValue(name, out var v) ? v?.ToString() : null;

    private static T? Arg<T>(IList<object?> args) where T : class => args.OfType<T>().FirstOrDefault();

    /// <summary>Propriedade da resposta por nome (anônima "store" ou record "Store").</summary>
    private static object? Prop(object? value, string name) =>
        value?.GetType().GetProperty(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase)?.GetValue(value);

    private static (string? Action, object? Details) Describe(
        string method, string route, IList<object?> args, HttpContext http, object? value, PlatformStoreDto? before)
    {
        var userId = http.Request.RouteValues.TryGetValue("userId", out var u) ? u?.ToString() : null;
        return (method.ToUpperInvariant(), route) switch
        {
            ("POST", "" or "/") => ("store.create", new { name = Arg<UpsertPlatformStoreRequest>(args)?.Name }),
            // Sem a senha temporária: só o que identifica a loja criada.
            ("POST", "/provision") => ("store.provision", Arg<Catalog.Api.Platform.Stores.DevCreateStoreRequest>(args) is { } p
                ? new { name = p.Name, slug = p.Slug, segment = p.Segment, plan = p.Plan } : null),
            ("PUT", "/{id:guid}") => ("store.update", new { name = Arg<UpsertPlatformStoreRequest>(args)?.Name }),
            ("DELETE", "/{id:guid}") => ("store.delete", new { name = before?.Name }),
            ("POST", "/{id:guid}/purge") => ("store.purge", value),
            ("POST", "/{id:guid}/support-access") => ("store.support-access", null), // o código nunca entra no histórico
            ("POST", "/{id:guid}/duplicate") => ("store.duplicate", new { copyId = (value as PlatformStoreDto)?.Id }),
            ("POST", "/{id:guid}/payments") => ("payment.register", Arg<RegisterPlatformPaymentRequest>(args) is { } p
                ? new { amount = p.Amount, paidAt = p.PaidAt, note = p.Note, nextDueAt = p.NextDueAt, months = p.Months, method = p.Method } : null),
            ("POST", "/{id:guid}/payments/{paymentId}/reverse") => ("payment.reverse", new
            {
                paymentId = http.Request.RouteValues.TryGetValue("paymentId", out var pid) ? pid?.ToString() : null,
                reason = Arg<ReversePlatformPaymentRequest>(args)?.Reason,
            }),
            ("PATCH", "/{id:guid}/billing") => ("billing.update", Arg<UpdatePlatformBillingRequest>(args) is { } b
                ? new
                {
                    monthlyFee = b.MonthlyFee, courtesy = b.Courtesy, courtesyUntil = b.CourtesyUntil, nextDueAt = b.NextDueAt,
                    cycle = b.BillingCycleMonths, dueDay = b.ClearDueDay == true ? (int?)0 : b.DueDay, discount = b.DiscountPercent,
                    pendingFee = b.PendingMonthlyFee, pendingFrom = b.PendingFeeFrom, clearPendingFee = b.ClearPendingFee,
                } : null),
            ("PUT", "/billing-defaults") => ("billing.defaults", Arg<Catalog.Api.Platform.Billing.UpdateBillingDefaultsRequest>(args) is { } bd
                ? new { trialDays = bd.TrialDays, monthlyFee = bd.MonthlyFee } : null),
            ("PUT", "/site-seasonal") => ("site.seasonal", Arg<Catalog.Api.Platform.Settings.UpdateSiteSeasonalRequest>(args) is { } ss
                ? (string.IsNullOrWhiteSpace(ss.Theme) ? new { theme = "christmas", enabled = ss.Christmas } : new { theme = ss.Theme.Trim().ToLowerInvariant(), enabled = ss.Enabled })
                : null),
            ("POST", "/prospects") => ("prospect.create", new { name = Arg<Catalog.Api.Platform.Prospects.UpsertProspectRequest>(args)?.Name }),
            ("PATCH", "/prospects/{prospectId:guid}") => ("prospect.update", new { prospectId = Route(http, "prospectId"), status = Arg<Catalog.Api.Platform.Prospects.UpsertProspectRequest>(args)?.Status }),
            ("DELETE", "/prospects/{prospectId:guid}") => ("prospect.delete", new { prospectId = Route(http, "prospectId") }),
            ("POST", "/prospects/import") => ("prospect.import", new { imported = Prop(value, "imported") }),
            // Toque e atualização do Google não entram: são rotina, não alteração de cadastro.
            ("POST", "/{id:guid}/block") => (Arg<SetPlatformStoreBlockedRequest>(args)?.Blocked == true ? "store.block" : "store.unblock", null),
            ("PATCH", "/{id:guid}/segment") => ("segment.change", new
            {
                segment = Arg<SetPlatformSegmentRequest>(args)?.Segment,
                applied = Prop(value, "applied"),
            }),
            ("PATCH", "/{id:guid}/appearance") => ("appearance.update", new { tipoCard = Arg<Catalog.Api.Platform.Stores.UpdateStoreAppearanceRequest>(args)?.TipoCard, menuLayout = Arg<Catalog.Api.Platform.Stores.UpdateStoreAppearanceRequest>(args)?.MenuLayout }),
            ("POST", "/{id:guid}/logo") => ("logo.update", null),
            ("POST", "/{id:guid}/gallery") => ("gallery.add", null),
            ("DELETE", "/{id:guid}/gallery/{imageId}") => ("gallery.remove", null),
            ("POST", "/{id:guid}/users") => ("user.create", Arg<CreateStoreUserRequest>(args) is { } c
                ? new { username = c.Username, role = c.Role } : null), // sem senha
            ("POST", "/{id:guid}/users/{userId:int}/reset-password") => ("user.reset-password", new { userId }), // sem senha
            ("DELETE", "/{id:guid}/users/{userId:int}") => ("user.delete", new { userId }),
            _ => (null, null), // leituras, /audit (grava sozinho), billing/run e cleanup/run
        };
    }
}
