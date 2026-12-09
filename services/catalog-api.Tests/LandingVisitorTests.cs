using Catalog.Api.Services;
using Xunit;

namespace Catalog.Api.Tests;

public class LandingVisitorTests
{
    private const string AndroidChrome = "Mozilla/5.0 (Linux; Android 14; SM-A145M) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36";
    private const string IphoneSafari = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1";
    private const string IphoneInstagram = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/22B83 Instagram 357.0.0.25.101 (iPhone14,5; iOS 18_1; pt_BR)";
    private const string WindowsEdge = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0";
    private const string MacSafari = "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Safari/605.1.15";
    private const string AndroidTabletSamsung = "Mozilla/5.0 (Linux; Android 13; SM-X200) AppleWebKit/537.36 (KHTML, like Gecko) SamsungBrowser/26.0 Chrome/122.0.0.0 Safari/537.36";

    [Theory]
    [InlineData(AndroidChrome, null, "celular", "android", "chrome")]
    [InlineData(IphoneSafari, null, "celular", "ios", "safari")]
    [InlineData(IphoneInstagram, null, "celular", "ios", "instagram")]
    [InlineData(WindowsEdge, null, "computador", "windows", "edge")]
    [InlineData(MacSafari, false, "computador", "macos", "safari")]
    [InlineData(MacSafari, true, "tablet", "ios", "safari")]
    [InlineData(AndroidTabletSamsung, null, "tablet", "android", "samsung")]
    public void ParsesUserAgent(string ua, bool? touch, string device, string os, string browser)
    {
        Assert.Equal(device, LandingVisitor.Device(ua, touch));
        Assert.Equal(os, LandingVisitor.Os(ua, touch));
        Assert.Equal(browser, LandingVisitor.Browser(ua));
    }

    [Theory]
    [InlineData("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)")]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) HeadlessChrome/120.0 Safari/537.36")]
    [InlineData("facebookexternalhit/1.1")]
    public void DetectsBots(string? ua) => Assert.True(LandingVisitor.IsBot(ua));

    [Theory]
    [InlineData(AndroidChrome)]
    [InlineData("")]
    [InlineData(null)]
    public void RealBrowserOrMissingUserAgentStillCounts(string? ua) => Assert.False(LandingVisitor.IsBot(ua));

    [Theory]
    [InlineData("instagram", null, "chrome", "instagram")]
    [InlineData("IG", null, "chrome", "instagram")]
    [InlineData("fb-ads", null, "chrome", "facebook")]
    [InlineData("newsletter", null, "chrome", "outra-campanha")]
    [InlineData(null, "https://www.google.com.br/", "chrome", "google")]
    [InlineData(null, "l.instagram.com", "chrome", "instagram")]
    [InlineData(null, "chatgpt.com", "chrome", "ia")]
    [InlineData(null, "blog.exemplo.com", "chrome", "outro-site")]
    [InlineData(null, "https://wadelivery.com.br/planos", "chrome", "direto")]
    [InlineData(null, null, "instagram", "instagram")]
    [InlineData(null, null, "safari", "direto")]
    public void ClassifiesSource(string? utm, string? referrer, string browser, string expected) =>
        Assert.Equal(expected, LandingVisitor.Source(utm, referrer, browser));

    [Fact]
    public void ShortMarksOnlyMatchWholeWords() =>
        Assert.Equal("outro-site", LandingVisitor.Source(null, "wadeliveryparceiros.com", "chrome"));

    [Fact]
    public void BuildsVisitRows()
    {
        var dims = LandingVisitor.From(new LandingVisitorRequest(Uf: "sp", City: "São Paulo", Country: "BR", Returning: true), AndroidChrome);
        var rows = LandingVisitor.Rows(dims, signup: false, hourSaoPaulo: 20).ToList();
        Assert.Contains(("v_device", "celular"), rows);
        Assert.Contains(("v_uf", "SP"), rows);
        Assert.Contains(("v_city", "SP|São Paulo"), rows);
        Assert.Contains(("v_hour", "20"), rows);
        Assert.Contains(("v_return", "voltou"), rows);
        Assert.Contains(("v_source", "direto"), rows);
    }

    [Fact]
    public void ForeignOrInvalidLocationDropsStateAndCity()
    {
        var foreign = LandingVisitor.Rows(LandingVisitor.From(new LandingVisitorRequest(Uf: "CA", City: "Lisboa", Country: "PT"), WindowsEdge), false, 10).ToList();
        Assert.Contains(("v_uf", "exterior"), foreign);
        Assert.Contains(("v_country", "PT"), foreign);
        Assert.DoesNotContain(foreign, r => r.Event == "v_city");

        var junk = LandingVisitor.Rows(LandingVisitor.From(new LandingVisitorRequest(Uf: "SP", City: "<script>"), WindowsEdge), false, 10).ToList();
        Assert.Contains(("v_uf", "SP"), junk);
        Assert.DoesNotContain(junk, r => r.Event == "v_city");

        var unknown = LandingVisitor.Rows(LandingVisitor.From(null, WindowsEdge), false, 10).ToList();
        Assert.Contains(("v_uf", "-"), unknown);
        Assert.DoesNotContain(unknown, r => r.Event == "v_return");
    }

    [Fact]
    public void SignupRowsOnlyCarryDeviceSourceAndState()
    {
        var dims = LandingVisitor.From(new LandingVisitorRequest(Uf: "MG", UtmSource: "instagram"), IphoneSafari);
        var rows = LandingVisitor.Rows(dims, signup: true, hourSaoPaulo: 9).ToList();
        Assert.Equal([("s_device", "celular"), ("s_source", "instagram"), ("s_uf", "MG")], rows);
    }
}
