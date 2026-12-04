using Catalog.Api;
using Catalog.Api.Models;

namespace Catalog.Api.Tests;

public class LeadTimeTests
{
    [Theory]
    [InlineData(null, null, true)]
    [InlineData(0, null, true)]        // volta a pronta entrega
    [InlineData(2, "days", true)]
    [InlineData(60, "days", true)]
    [InlineData(61, "days", false)]
    [InlineData(168, "hours", true)]
    [InlineData(169, "hours", false)]
    [InlineData(-1, "days", false)]
    [InlineData(2, "semanas", false)]
    public void ValidatesProductLeadTime(int? value, string? unit, bool valid)
    {
        Assert.Equal(valid, LeadTime.ValidateProduct(value, unit) is null);
    }

    [Fact]
    public void ProductRequestValidationIncludesLeadTime()
    {
        var bad = new UpsertProductRequest(null, "bolos", "Bolo de Festa", 120, true, null, null, LeadTimeValue: 90, LeadTimeUnit: "days");
        Assert.NotNull(CatalogInputValidation.ValidateProduct(bad));
    }

    [Theory]
    [InlineData("18:00", true)]
    [InlineData("", true)]
    [InlineData("8:00", false)]
    [InlineData("25:00", false)]
    [InlineData("18h", false)]
    public void ValidatesCutoff(string value, bool valid)
    {
        Assert.Equal(valid, LeadTime.IsValidCutoff(value));
    }

    [Fact]
    public void CutoffAndMaxAdvanceDefaults()
    {
        Assert.Equal("18:00", LeadTime.EffectiveCutoff(null));
        Assert.Equal("", LeadTime.EffectiveCutoff(LeadTime.StoredCutoff("")));
        Assert.Equal("17:30", LeadTime.EffectiveCutoff(LeadTime.StoredCutoff(" 17:30 ")));
        Assert.Equal(30, LeadTime.EffectiveMaxAdvance(null));
        Assert.Equal(30, LeadTime.EffectiveMaxAdvance(500));
        Assert.Equal(60, LeadTime.EffectiveMaxAdvance(60));
        Assert.Equal("hours", LeadTime.NormalizeUnit("HOURS"));
        Assert.Equal("days", LeadTime.NormalizeUnit(null));
    }

    [Fact]
    public void PatchStoreAcceptsEncomendaToggle()
    {
        Assert.Null(CatalogInputValidation.ValidatePatchStore(new PatchStoreRequest { AcceptScheduledOrders = false }));
    }

    [Fact]
    public void PatchStoreValidatesEncomendaRules()
    {
        Assert.NotNull(CatalogInputValidation.ValidatePatchStore(new PatchStoreRequest { OrderCutoff = "99:99" }));
        Assert.NotNull(CatalogInputValidation.ValidatePatchStore(new PatchStoreRequest { MaxAdvanceDays = 0 }));
        Assert.NotNull(CatalogInputValidation.ValidatePatchStore(new PatchStoreRequest { BestSellersMinSales = -1 }));
        Assert.NotNull(CatalogInputValidation.ValidatePatchStore(new PatchStoreRequest { BestSellersMinSales = 1001 }));
        Assert.Null(CatalogInputValidation.ValidatePatchStore(new PatchStoreRequest { BestSellersMinSales = 0 }));
        Assert.Null(CatalogInputValidation.ValidatePatchStore(new PatchStoreRequest { BestSellersMinSales = 10 }));
        Assert.Null(CatalogInputValidation.ValidatePatchStore(new PatchStoreRequest { OrderCutoff = "", MaxAdvanceDays = 60 }));
    }
}
