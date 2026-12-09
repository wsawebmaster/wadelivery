using Catalog.Api.Platform.Stores;
using Catalog.Api.Services;
using Xunit;

namespace Catalog.Api.Tests;

public class DevStoreCreationTests
{
    private static DevCreateStoreRequest Valid() => new(
        " Lanche do Zé ", "Lanche-Do-Ze", "lanchonete", "crescimento", "(16) 99123-4567", "ze@exemplo.com.br",
        "14400-000", "Rua A", "10", "Centro", "Franca", "sp", "5,00", "5");

    [Fact]
    public void MapsToQuickSignupThatPassesTheSameValidation()
    {
        var request = DevStoreCreation.ToSignupRequest(Valid());
        Assert.True(request.ModoRapido);
        Assert.Equal("Lanche do Zé", request.Nome);
        Assert.Equal("lanche-do-ze", request.Slug);
        Assert.Equal("fixa", request.TipoEntrega);
        Assert.Equal("crescimento", request.PlanoDesejado);
        Assert.Equal(DevStoreCreation.Source, request.OrigemUtmSource);
        Assert.Null(StoreProvisioningService.Validate(request));
    }

    [Fact]
    public void KeepsSignupRulesForInvalidData()
    {
        Assert.NotNull(StoreProvisioningService.Validate(DevStoreCreation.ToSignupRequest(Valid() with { Slug = "admin" })));
        Assert.NotNull(StoreProvisioningService.Validate(DevStoreCreation.ToSignupRequest(Valid() with { DeliveryFee = "5,30" })));
        Assert.NotNull(StoreProvisioningService.Validate(DevStoreCreation.ToSignupRequest(Valid() with { Phone = "123" })));
        // Sem plano escolhido: nasce no teste e vira o Essencial (PlanoDesejado nulo, como no cadastro).
        Assert.Null(DevStoreCreation.ToSignupRequest(Valid() with { Plan = " " }).PlanoDesejado);
    }
}
