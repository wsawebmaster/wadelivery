using Catalog.Api;
using Catalog.Api.Models;

namespace Catalog.Api.Tests;

/// <summary>WhatsApp sempre com DDI 55: sem ele o link abre outro número (o "1" vira código dos EUA).</summary>
public class WhatsappNormalizationTests
{
    [Theory]
    [InlineData("11912345678", "5511912345678")]          // celular com DDD
    [InlineData("(11) 91234-5678", "5511912345678")]      // com máscara
    [InlineData("1133334444", "551133334444")]             // fixo com DDD
    [InlineData("011912345678", "5511912345678")]          // zero de discagem
    [InlineData("5511912345678", "5511912345678")]         // já com DDI
    [InlineData("+55 16 99249-6886", "5516992496886")]     // formato internacional (Fabin)
    public void Brazilian_numbers_get_the_55_country_code(string input, string expected) =>
        Assert.Equal(expected, CatalogInputValidation.NormalizeWhatsapp(input));

    [Fact]
    public void Store_patch_saves_the_number_with_55()
    {
        var body = new PatchStoreRequest { Whatsapp = "(11) 91234-5678" };
        Assert.Null(CatalogInputValidation.ValidatePatchStore(body));
        Assert.Equal("5511912345678", body.Whatsapp);
    }

    [Fact]
    public void Too_short_number_is_still_refused()
    {
        Assert.Equal("WhatsApp inválido.", CatalogInputValidation.ValidatePatchStore(new PatchStoreRequest { Whatsapp = "91234-5678" }));
    }
}
