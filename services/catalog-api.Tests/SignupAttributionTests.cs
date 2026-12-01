using Catalog.Api.Models;
using Catalog.Api.Services;

namespace Catalog.Api.Tests;

public class SignupAttributionTests
{
    [Theory]
    [InlineData("Instagram", "instagram")]
    [InlineData("  Instagram Ads ", "instagram-ads")]
    [InlineData("promoção_dezembro", "promocao_dezembro")]
    [InlineData("<script>alert(1)</script>", "scriptalert1script")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    [InlineData("---", null)]
    public void Token_KeepsOnlySafeLowercaseCharacters(string? input, string? expected)
    {
        Assert.Equal(expected, SignupAttribution.Token(input));
    }

    [Fact]
    public void Token_IsCappedAt60Characters()
    {
        Assert.Equal(SignupAttribution.MaxTokenLength, SignupAttribution.Token(new string('a', 200))!.Length);
    }

    [Theory]
    [InlineData("https://www.instagram.com/p/abc?x=1", "instagram.com")]
    [InlineData("https://l.instagram.com/?u=https%3A%2F%2Fwadelivery.com.br", "instagram.com")]
    [InlineData("https://lm.facebook.com/l.php?u=x", "facebook.com")]
    [InlineData("https://m.facebook.com/", "facebook.com")]
    [InlineData("www.google.com.br", "google.com.br")]
    [InlineData("https://www.wadelivery.com.br/planos", null)]
    [InlineData("http://localhost:3000/criar-loja", null)]
    [InlineData("https://wadelivery-git-x.vercel.app/", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("ftp://example.com", null)]
    [InlineData("", null)]
    public void Referrer_KeepsOnlyExternalDomain(string input, string? expected)
    {
        Assert.Equal(expected, SignupAttribution.Referrer(input));
    }

    [Theory]
    [InlineData("instagram", "instagram")]
    [InlineData("Indicação", "indicacao")]
    [InlineData("YouTube-TikTok", "youtube-tiktok")]
    [InlineData("tv", null)]
    [InlineData(null, null)]
    public void HowFound_OnlyFromClosedList(string? input, string? expected)
    {
        Assert.Equal(expected, SignupAttribution.HowFound(input));
    }

    [Fact]
    public void From_NormalizesTheWholeRequest()
    {
        var origin = SignupAttribution.From(new CriarLojaRequest
        {
            OrigemUtmSource = "Instagram",
            OrigemUtmMedium = "cpc",
            OrigemUtmCampaign = "Natal 2026",
            OrigemSite = "https://l.instagram.com/x",
            ComoConheceu = "instagram"
        });

        Assert.Equal(new SignupOrigin("instagram", "cpc", "natal-2026", "instagram.com", "instagram"), origin);
        Assert.Equal(new SignupOrigin(null, null, null, null, null), SignupAttribution.From(new CriarLojaRequest()));
    }

    [Theory]
    [InlineData("visit", "home", "visit", "home")]
    [InlineData("VISIT", " Criar-Loja ", "visit", "criar-loja")]
    [InlineData("signup_step", "3", "signup_step", "3")]
    [InlineData("signup_done", null, "signup_done", "-")]
    [InlineData("cta", "whatsapp", "cta", "whatsapp")]
    public void LandingEvent_AcceptsKnownEvents(string evt, string? key, string expectedEvent, string expectedKey)
    {
        Assert.Equal((expectedEvent, expectedKey), MarketingCounters.Normalize(evt, key));
    }

    [Theory]
    [InlineData("visit", "/admin")]
    [InlineData("signup_step", "9")]
    [InlineData("hack", "x")]
    [InlineData(null, null)]
    [InlineData("cta", null)]
    public void LandingEvent_RejectsUnknownEventsOrKeys(string? evt, string? key)
    {
        Assert.Null(MarketingCounters.Normalize(evt, key));
    }

    [Fact]
    public void TodaySaoPaulo_UsesBrazilTime()
    {
        // 02:00 UTC de 02/12 ainda é 01/12 em São Paulo (UTC-3).
        Assert.Equal(new DateOnly(2026, 12, 1), MarketingCounters.TodaySaoPaulo(new DateTime(2026, 12, 2, 2, 0, 0, DateTimeKind.Utc)));
    }
}
