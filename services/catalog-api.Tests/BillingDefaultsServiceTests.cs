using Catalog.Api.Platform;
using Catalog.Api.Platform.Billing;
using Catalog.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Catalog.Api.Tests;

/// <summary>Padrões de cobrança das lojas novas sem banco (modo JSON) e padrões da configuração.</summary>
public class BillingDefaultsServiceTests
{
    [Fact]
    public void Config_defaults_are_30_trial_days_and_150_monthly_fee()
    {
        var options = BillingOptions.FromConfig(new ConfigurationBuilder().Build());
        Assert.Equal(30, options.TrialDays);
        Assert.Equal(150m, options.DefaultMonthlyFee);
    }

    [Fact]
    public async Task Without_database_returns_config_values_and_refuses_update()
    {
        var options = new BillingOptions(BlockAfterDays: 5, TrialDays: 30, DefaultMonthlyFee: 150m, ManualUnblockGraceDays: 3);
        var service = new BillingDefaultsService(new ServiceCollection().BuildServiceProvider(), options);

        var current = await service.GetAsync();
        Assert.Equal(30, current.TrialDays);
        Assert.Equal(150m, current.MonthlyFee);
        Assert.False(current.Editable);

        var update = await service.UpdateAsync(new UpdateBillingDefaultsRequest(15, 99.5m));
        Assert.Equal(ServiceStatus.Conflict, update.Status);
    }
}
