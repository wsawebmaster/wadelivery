using Catalog.Api.Platform.Settings;
using Catalog.Api.Platform;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Catalog.Api.Tests;

/// <summary>Natal da landing ligado/desligado pelo painel Dev (platform_settings).</summary>
public class SiteSeasonalTests
{
    [Theory]
    [InlineData("on", true)]
    [InlineData(" OFF ", false)]
    [InlineData("", null)]
    [InlineData("talvez", null)]
    [InlineData(null, null)]
    public void Parse_accepts_only_on_and_off(string? value, bool? expected) =>
        Assert.Equal(expected, SiteSeasonalRules.Parse(value));

    [Fact]
    public void Format_round_trips()
    {
        Assert.True(SiteSeasonalRules.Parse(SiteSeasonalRules.Format(true)));
        Assert.False(SiteSeasonalRules.Parse(SiteSeasonalRules.Format(false)));
    }

    [Fact]
    public void Old_format_without_theme_changes_only_christmas()
    {
        Assert.Equal((SiteSeasonalRules.ChristmasKey, (bool?)false), SiteSeasonalRules.ResolveUpdate(new UpdateSiteSeasonalRequest(false)));
        Assert.Equal((SiteSeasonalRules.ChristmasKey, (bool?)null), SiteSeasonalRules.ResolveUpdate(new UpdateSiteSeasonalRequest(null)));
    }

    [Fact]
    public void Theme_picks_the_key_and_ignores_the_old_field()
    {
        Assert.Equal((SiteSeasonalRules.NewYearKey, (bool?)true),
            SiteSeasonalRules.ResolveUpdate(new UpdateSiteSeasonalRequest(Christmas: false, Theme: " NewYear ", Enabled: true)));
        Assert.Equal((SiteSeasonalRules.ChristmasKey, (bool?)null),
            SiteSeasonalRules.ResolveUpdate(new UpdateSiteSeasonalRequest(Christmas: true, Theme: "christmas", Enabled: null)));
        Assert.Null(SiteSeasonalRules.ResolveUpdate(new UpdateSiteSeasonalRequest(null, Theme: "carnaval", Enabled: true)).Key);
    }

    [Fact]
    public void Turning_one_theme_on_turns_the_other_off()
    {
        Assert.Equal(SiteSeasonalRules.NewYearKey, SiteSeasonalRules.KeyToTurnOff(SiteSeasonalRules.ChristmasKey, true));
        Assert.Equal(SiteSeasonalRules.ChristmasKey, SiteSeasonalRules.KeyToTurnOff(SiteSeasonalRules.NewYearKey, true));
        Assert.Null(SiteSeasonalRules.KeyToTurnOff(SiteSeasonalRules.ChristmasKey, false));
        Assert.Null(SiteSeasonalRules.KeyToTurnOff(SiteSeasonalRules.NewYearKey, null));
    }

    [Fact]
    public async Task Without_database_uses_site_default_and_refuses_update()
    {
        var service = new SiteSeasonalService(new ServiceCollection().BuildServiceProvider(), new MemoryCache(new MemoryCacheOptions()));

        var current = await service.GetAsync();
        Assert.Null(current.Christmas);
        Assert.False(current.Editable);
        Assert.Null(current.NewYear);
        var pub = await service.GetPublicAsync();
        Assert.Null(pub.Christmas);
        Assert.Null(pub.NewYear);

        var update = await service.UpdateAsync(new UpdateSiteSeasonalRequest(false));
        Assert.Equal(ServiceStatus.Conflict, update.Status);
    }
}
