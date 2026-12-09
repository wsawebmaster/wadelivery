using Catalog.Api.Data;
using Catalog.Api.Models;
using Catalog.Api.Repositories;
using Catalog.Api.Services;
using Microsoft.Extensions.Caching.Memory;
using SixLabors.ImageSharp;

namespace Catalog.Api.Platform.Stores;

/// <summary>
/// Loja criada pelo painel Dev (/admin/lojas → "Criar loja"). Os campos do cadastro rápido do /criar-loja;
/// os valores em dinheiro/distância vão como texto, no mesmo formato do formulário público.
/// </summary>
public sealed record DevCreateStoreRequest(
    string? Name,
    string? Slug,
    string? Segment,
    string? Plan,
    string? Phone,
    string? Email,
    string? Cep,
    string? Address,
    string? Number,
    string? District,
    string? City,
    string? State,
    string? DeliveryFee,
    string? MaxDeliveryKm);

/// <summary>Resposta: o registro da plataforma (para abrir a página) e os dados de acesso (senha exibida uma vez).</summary>
public sealed record DevCreateStoreResponse(PlatformStoreDto? Store, CreateCompleteStoreResult Result);

/// <summary>
/// Mesmo provisionamento do cadastro público (<see cref="StoreProvisioningService"/>: loja, dono com senha
/// temporária, cardápio de exemplo, logo padrão, garçom e Teste Grátis/impressões), sem CAPTCHA, sem conferir o
/// domínio do e-mail e sem a cota por IP — quem chama é o Dev autenticado. Sem aviso de "nova loja" ao dono da
/// plataforma (foi ele quem criou); o e-mail de confirmação segue a mesma regra do cadastro (desligado por padrão).
/// </summary>
public static class DevStoreCreation
{
    /// <summary>Origem gravada no cadastro: aparece como canal próprio no Marketing.</summary>
    public const string Source = "painel-dev";

    public static CriarLojaRequest ToSignupRequest(DevCreateStoreRequest body) => new()
    {
        Nome = body.Name?.Trim() ?? "",
        Slug = body.Slug?.Trim().ToLowerInvariant() ?? "",
        Segmento = body.Segment?.Trim() ?? "",
        PlanoDesejado = string.IsNullOrWhiteSpace(body.Plan) ? null : body.Plan.Trim(),
        Telefone = body.Phone?.Trim() ?? "",
        Email = body.Email?.Trim() ?? "",
        Cep = body.Cep?.Trim() ?? "",
        Endereco = body.Address?.Trim() ?? "",
        Numero = body.Number?.Trim() ?? "",
        Bairro = body.District?.Trim() ?? "",
        Cidade = body.City?.Trim() ?? "",
        Estado = body.State?.Trim() ?? "",
        TipoEntrega = "fixa",
        TaxaEntregaFixa = body.DeliveryFee?.Trim(),
        DistanciaMaximaKm = body.MaxDeliveryKm?.Trim(),
        ModoRapido = true,
        OrigemUtmSource = Source,
    };

    public static async Task<IResult> CreateAsync(DevCreateStoreRequest? body, IServiceProvider services, CancellationToken ct)
    {
        if (body is null) return Results.BadRequest(new { error = "Dados da loja não informados." });
        var provisioning = services.GetService<StoreProvisioningService>();
        if (provisioning is null)
            return Results.Json(new { error = "A criação de lojas requer persistência PostgreSQL." }, statusCode: StatusCodes.Status503ServiceUnavailable);

        var request = ToSignupRequest(body);
        if (StoreProvisioningService.Validate(request) is { } error)
            return Results.BadRequest(new { error });

        CreateCompleteStoreResult result;
        try
        {
            result = await provisioning.CreateAsync(request, ct);
        }
        catch (StoreProvisioningConflictException ex)
        {
            return Results.Conflict(new { error = ex.Message });
        }
        catch (InvalidDataException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
        catch (UnknownImageFormatException)
        {
            return Results.BadRequest(new { error = "Imagem em formato inválido." });
        }

        // Link "Confirmar e criar senha" (mesma regra do cadastro; falha no envio não desfaz a criação).
        if (services.GetService<EmailConfirmationService>() is { } confirmation)
        {
            var sent = await confirmation.SendForNewStoreAsync(result.AdminUsername, request.Nome.Trim(), result.Slug, CancellationToken.None);
            result = result with { EmailSent = sent };
        }

        // O provisionamento grava direto no banco: a lista em cache (5 min) ainda não tem a loja nova.
        services.GetService<IMemoryCache>()?.Remove(CatalogCacheKeys.PlatformStores);
        PlatformStoreDto? store = null;
        if (services.GetService<IPlatformStoreReader>() is { } reader)
            store = (await reader.ListAsync(ct)).FirstOrDefault(p => p.StoreId == result.StoreId);
        return Results.Created(store is null ? result.PublicUrl : $"/api/v1/admin/platform-stores/{store.Id}",
            new DevCreateStoreResponse(store, result));
    }
}
