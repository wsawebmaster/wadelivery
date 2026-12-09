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
    public async Task Without_database_uses_site_default_and_refuses_update()
    {
        var service = new SiteSeasonalService(new ServiceCollection().BuildServiceProvider(), new MemoryCache(new MemoryCacheOptions()));

        var current = await service.GetAsync();
        Assert.Null(current.Christmas);
        Assert.False(current.Editable);
        Assert.Null((await service.GetPublicAsync()).Christmas);

        var update = await service.UpdateAsync(new UpdateSiteSeasonalRequest(false));
        Assert.Equal(ServiceStatus.Conflict, update.Status);
    }
}
