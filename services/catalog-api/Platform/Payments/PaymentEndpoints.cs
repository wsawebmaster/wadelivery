using System.Text.Json;
using Catalog.Api.MultiTenancy;
using Catalog.Api.Platform.Endpoints;
using Catalog.Api.Services;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Catalog.Api.Platform.Payments;

public static class PaymentsModule
{
    public static IServiceCollection AddPaymentsModule(this IServiceCollection services, IConfiguration config)
    {
        var options = PaymentsOptions.FromConfig(config);
        services.TryAddSingleton(options);
        if (options.IsActive)
            services.AddHttpClient<IPaymentGateway, AsaasGateway>(c => c.Timeout = TimeSpan.FromSeconds(20));
        else
            services.TryAddSingleton<IPaymentGateway, DisabledPaymentGateway>();
        services.TryAddScoped<IAutoBillingService, AutoBillingService>();
        return services;
    }
}

public sealed record StoreDocumentRequest(string? Document);

/// <summary>
/// Rotas da cobrança automática: webhook do Asaas (sem login, token no header), ações do Dev na loja e
/// CPF/CNPJ informado pelo lojista para emitir a fatura.
/// </summary>
public static class PaymentEndpoints
{
    public const string WebhookPath = "/payments/webhooks/asaas";

    public static void MapPaymentEndpoints(this RouteGroupBuilder api, RouteGroupBuilder admin)
    {
        // Webhook: valida o token (asaas-access-token), grava o evento e responde 200 rápido. Evento com
        // erro fica registrado e a conciliação diária aplica depois (o Asaas pausa a fila após 15 falhas).
        api.MapPost(WebhookPath, async (HttpRequest request, IAutoBillingService billing, CancellationToken ct) =>
        {
            if (!billing.WebhookTokenMatches(request.Headers["asaas-access-token"].ToString()))
                return Results.Unauthorized();
            JsonElement body;
            try
            {
                using var doc = await JsonDocument.ParseAsync(request.Body, cancellationToken: ct);
                body = doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { error = "JSON inválido." });
            }
            var outcome = await billing.HandleWebhookAsync(body, ct);
            return Results.Ok(new { received = true, outcome });
        }).AllowAnonymous().RequireRateLimiting("payments-webhook");

        var platform = api.MapGroup(PlatformEndpoints.Prefix).RequireAuthorization("PlatformDev");
        platform.AddEndpointFilter(PlatformAuditFilter.InvokeAsync);

        platform.MapGet("/auto-billing/status", (PaymentsOptions options) =>
            Results.Ok(new
            {
                enabled = options.IsActive,
                sandbox = options.IsSandbox,
                provider = "asaas",
                webhookConfigured = !string.IsNullOrEmpty(options.WebhookToken),
                // Ligada sem chave: no Docker, o "$" da chave do Asaas no .env vira variável e a chave chega vazia.
                keyMissing = options.Enabled && string.IsNullOrWhiteSpace(options.ApiKey),
            }));

        platform.MapPost("/{id:guid}/auto-billing/sync", async (Guid id, IAutoBillingService billing, CancellationToken ct) =>
            (await billing.ReconcileStoreAsync(id, true, ct)).ToHttp());

        // Só no sandbox: paga a fatura em aberto mais antiga no Asaas e concilia (teste sem dinheiro real).
        platform.MapPost("/{id:guid}/auto-billing/simulate-payment", async (Guid id, IAutoBillingService billing, CancellationToken ct) =>
            (await billing.SimulatePaymentAsync(id, ct)).ToHttp());

        platform.MapPost("/{id:guid}/auto-billing/enable", async (Guid id, IAutoBillingService billing, CancellationToken ct) =>
            (await billing.EnableAsync(id, ct)).ToHttp());

        platform.MapPost("/{id:guid}/auto-billing/disable", async (Guid id, IAutoBillingService billing, CancellationToken ct) =>
            (await billing.DisableAsync(id, ct)).ToHttp());

        // Lojista: CPF/CNPJ para a fatura. Liberado mesmo com a loja bloqueada (StoreBlockedWriteFilter),
        // senão a loja vencida não conseguiria pagar.
        // Lojista: "Assinatura e pagamentos" (faturas do Asaas, histórico e forma de pagamento).
        admin.MapGet("/billing/subscription", async (TenantContext tenant, IAutoBillingService billing, CancellationToken ct) =>
        {
            if (!tenant.TryGetStoreId(out var storeId) || storeId <= 0)
                return Results.BadRequest(new { error = "Nenhum tenant foi informado." });
            return Results.Ok(await billing.GetStoreSubscriptionAsync(storeId, ct));
        });

        admin.MapPut("/billing/document", async (StoreDocumentRequest body, TenantContext tenant, IAutoBillingService billing, CancellationToken ct) =>
        {
            if (!tenant.TryGetStoreId(out var storeId) || storeId <= 0)
                return Results.BadRequest(new { error = "Nenhum tenant foi informado." });
            return (await billing.SetDocumentAsync(storeId, body.Document, ct)).ToHttp();
        });
    }
}
