using Catalog.Api.Repositories;

namespace Catalog.Api.MultiTenancy;

/// <summary>
/// Loja bloqueada (manualmente pela plataforma, por mensalidade em atraso ou excluída): o painel do
/// lojista continua abrindo para consulta, mas cadastros, edições e exclusões são recusados aqui no
/// servidor. A situação vem do registro da loja na plataforma (o mesmo que tira o cardápio do ar).
/// Leituras e o reenvio do e-mail de confirmação seguem liberados.
/// </summary>
public sealed class StoreBlockedWriteFilter : IEndpointFilter
{
    public const string Message = "Loja bloqueada pela plataforma: o painel está só para consulta. Cadastros, alterações e exclusões voltam a funcionar quando a loja for desbloqueada.";

    // CPF/CNPJ da fatura: a loja bloqueada por atraso precisa conseguir pagar.
    private static readonly string[] AllowedPaths = ["/api/v1/admin/email-confirmation/resend", "/api/v1/admin/billing/document"];

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var http = ctx.HttpContext;
        var method = http.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
            return await next(ctx);
        var path = http.Request.Path.Value ?? "";
        if (AllowedPaths.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
            return await next(ctx);

        var tenant = http.RequestServices.GetRequiredService<TenantContext>();
        if (!tenant.TryGetStoreId(out var storeId) || storeId <= 0)
            return await next(ctx);

        if (await IsBlockedAsync(http.RequestServices, storeId, http.RequestAborted))
            return Results.Json(new { error = Message, blocked = true }, statusCode: StatusCodes.Status423Locked);
        return await next(ctx);
    }

    /// <summary>true quando a loja tem registro na plataforma e ele está inativo (bloqueada/excluída).</summary>
    public static async Task<bool> IsBlockedAsync(IServiceProvider services, int storeId, CancellationToken ct)
    {
        var reader = services.GetService<IPlatformStoreReader>();
        if (reader is null) return false;
        try
        {
            var stores = await reader.ListAsync(ct);
            var record = stores.FirstOrDefault(p => p.StoreId == storeId);
            return record is not null && !record.Active;
        }
        catch
        {
            return false; // sem a lista da plataforma, não trava o painel
        }
    }
}
