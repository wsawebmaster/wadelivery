using Catalog.Api.Services;

namespace Catalog.Api.Tests;

public class SampleCatalogTests
{
    [Theory]
    [InlineData("lanchonete")]
    [InlineData("hamburgueria")]
    [InlineData("pizzaria")]
    [InlineData("marmitaria")]
    [InlineData("acai")]
    [InlineData("salgaderia")]
    [InlineData("confeitaria")]
    [InlineData("acougue")]
    [InlineData("gas")]
    [InlineData("japones")]
    [InlineData("pastelaria")]
    [InlineData("esfiharia")]
    [InlineData("adega")]
    [InlineData("padaria")]
    public void Every_segment_has_two_products_with_existing_photo(string segment)
    {
        var menu = SampleCatalog.For(segment);
        Assert.Equal(2, menu.Products.Count);
        foreach (var p in menu.Products)
        {
            Assert.InRange(p.CategoryIndex, 0, menu.Categories.Count - 1);
            Assert.True(p.Price > 0);
            Assert.True(File.Exists(Path.Combine(SampleCatalog.AssetsDirectory, p.PhotoFile)), p.PhotoFile);
        }
    }

    [Fact]
    public void Old_acai_name_assai_still_maps_to_acai()
    {
        // O segmento Açaí já se chamou "assai": registros e pedidos antigos continuam funcionando.
        Assert.Equal("acai", SegmentPalettes.Normalize("assai"));
        Assert.Equal("acai", SegmentPalettes.Normalize("  ASSAI "));
        Assert.Equal("pizzaria", SegmentPalettes.Normalize(" Pizzaria "));
        Assert.Same(SampleCatalog.For("acai"), SampleCatalog.For("assai"));
        Assert.Same(SegmentPalettes.For("acai"), SegmentPalettes.For("assai"));
    }

    [Fact]
    public void Unknown_segment_falls_back_to_lanchonete()
    {
        Assert.Same(SampleCatalog.For("lanchonete"), SampleCatalog.For("xpto"));
    }

    [Theory]
    [InlineData("Pizzaria Bella Napoli", "PB")]
    [InlineData("Casa do Açaí", "CA")]
    [InlineData("Fabin", "F")]
    [InlineData("  ", "W")]
    public void Initials_skip_connectors(string name, string expected)
    {
        Assert.Equal(expected, DefaultLogo.Initials(name));
    }

    [Fact]
    public void Svg_escapes_store_name_and_uses_palette()
    {
        var svg = DefaultLogo.BuildSvg("<script>alert(1)</script> & Cia", "#ea580c");
        Assert.DoesNotContain("<script>", svg);
        Assert.StartsWith("<svg", svg);
        Assert.Contains("stop-color=\"#", svg);
        // cor inválida cai no padrão em vez de quebrar o SVG
        Assert.Contains("stop-color", DefaultLogo.BuildSvg("Loja", "javascript:x"));
    }
}
