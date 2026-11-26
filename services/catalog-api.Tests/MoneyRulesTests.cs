using Catalog.Api;
using Catalog.Api.Models;
using Catalog.Api.Platform.Billing;
using Catalog.Api.Services;

namespace Catalog.Api.Tests;

/// <summary>Valores em dinheiro digitados: só múltiplos de R$ 0,50 (valores já gravados continuam aceitos).</summary>
public class MoneyRulesTests
{
    [Theory]
    [InlineData("0", true)]
    [InlineData("0.50", true)]
    [InlineData("10", true)]
    [InlineData("10.50", true)]
    [InlineData("22.90", false)]
    [InlineData("1.99", false)]
    [InlineData("0.25", false)]
    public void Only_multiples_of_50_cents(string value, bool expected) =>
        Assert.Equal(expected, MoneyRules.IsHalfStep(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("22.90", "23.00")]
    [InlineData("22.70", "22.50")]
    [InlineData("22.75", "23.00")]
    [InlineData("0.20", "0.00")]
    public void Round_goes_to_the_nearest_multiple(string value, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            MoneyRules.Round(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Stored_legacy_value_is_still_accepted_but_a_new_one_is_not()
    {
        Assert.True(MoneyRules.IsAllowed(22.90m, stored: 22.90m));  // não mudou (ex.: só marcou indisponível)
        Assert.False(MoneyRules.IsAllowed(21.90m, stored: 22.90m)); // mudou para outro valor fora da regra
        Assert.True(MoneyRules.IsAllowed(23.00m, stored: 22.90m));  // ajustado
        Assert.False(MoneyRules.IsAllowed(22.90m));                 // valor novo
        Assert.True(MoneyRules.IsAllowed(null));
    }

    private static UpsertProductRequest Product(decimal price, decimal? media = null, decimal? inteira = null, decimal optionPrice = 2m) =>
        new("p1", "c1", "X-Teste", price, true, null)
        {
            PriceMedia = media,
            PriceInteira = inteira,
            ModifierGroups = [new ModifierGroupDto("g1", "Adicionais", Options: [new ModifierOptionDto("o1", "Bacon", optionPrice)])],
        };

    private static ProductDto Stored(decimal price, decimal optionPrice) =>
        new("p1", "X-Teste", price, true, null,
            ModifierGroups: [new ModifierGroupDto("g1", "Adicionais", Options: [new ModifierOptionDto("o1", "Bacon", optionPrice)])]);

    [Fact]
    public void New_product_needs_multiples_of_50_cents()
    {
        Assert.Null(MoneyRules.CheckProduct(Product(25m), existing: null));
        Assert.Contains("Preço:", MoneyRules.CheckProduct(Product(24.90m), existing: null));
        Assert.Contains("Preço da média", MoneyRules.CheckProduct(Product(30m, media: 29.90m, inteira: 45m), existing: null));
        Assert.Contains("Bacon", MoneyRules.CheckProduct(Product(25m, optionPrice: 2.99m), existing: null));
    }

    [Fact]
    public void Legacy_product_keeps_working_until_the_price_changes()
    {
        var stored = Stored(22.90m, 2.99m);
        Assert.Null(MoneyRules.CheckProduct(Product(22.90m, optionPrice: 2.99m), stored)); // sem mudar preços
        Assert.NotNull(MoneyRules.CheckProduct(Product(21.90m, optionPrice: 2.99m), stored));
        Assert.Null(MoneyRules.CheckProduct(Product(23m, optionPrice: 3m), stored));
    }

    [Theory]
    [InlineData("fixa", "7,90", null, null)]
    [InlineData("km", null, "1,99", "")]
    [InlineData("km", null, "2,00", "5,30")]
    public void Signup_delivery_fees_need_multiples_of_50_cents(string tipo, string? fixa, string? porKm, string? minima)
    {
        var request = new CriarLojaRequest { TipoEntrega = tipo, TaxaEntregaFixa = fixa, TaxaPorKm = porKm, TaxaMinima = minima, DistanciaMaximaKm = "5" };
        Assert.Null(StoreProvisioningService.ParseDelivery(request, out var error));
        Assert.Contains("múltiplos de R$ 0,50", error);
    }

    [Fact]
    public void Billing_amounts_need_multiples_of_50_cents_but_keep_the_stored_fee()
    {
        Assert.Contains("Valor do pagamento", BillingRequestValidator.Validate(new RegisterPlatformPaymentRequest { Amount = 99.90m, Months = 1 }));
        Assert.Null(BillingRequestValidator.Validate(new RegisterPlatformPaymentRequest { Amount = 99.50m, Months = 1 }));
        Assert.Contains("Mensalidade", BillingRequestValidator.Validate(new UpdatePlatformBillingRequest { MonthlyFee = 99.90m }));
        Assert.Null(BillingRequestValidator.Validate(new UpdatePlatformBillingRequest { MonthlyFee = 99.90m }, storedMonthlyFee: 99.90m));
        Assert.Contains("reajuste", BillingRequestValidator.Validate(new UpdatePlatformBillingRequest { PendingMonthlyFee = 129.90m, PendingFeeFrom = DateTime.UtcNow }));
    }

    [Fact]
    public void Sample_menus_use_multiples_of_50_cents() =>
        Assert.All(new[] { "lanchonete", "hamburgueria", "pizzaria", "marmitaria", "acai" },
            segment => Assert.All(SampleCatalog.For(segment).Products, p => Assert.True(MoneyRules.IsHalfStep(p.Price), $"{segment}: {p.Name} {p.Price}")));
}
