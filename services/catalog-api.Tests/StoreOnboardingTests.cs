using Catalog.Api.Platform;
using Catalog.Api.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Catalog.Api.Tests;

/// <summary>Progresso do checklist "Complete sua loja": normalização e comportamento sem banco.</summary>
public class StoreOnboardingTests
{
    [Fact]
    public void Normalize_keeps_known_steps_in_checklist_order_without_duplicates()
    {
        var (confirmed, done, total, firstPending) = OnboardingProgress.Normalize(new SaveOnboardingRequest(
            Confirmed: ["hours", "share"],
            Done: ["pix", " MAP ", "pix", "delivery"],
            Total: 11));

        Assert.Equal(["map", "delivery", "pix"], done);
        Assert.Equal(["hours", "share"], confirmed);
        Assert.Equal(11, total);
        Assert.Equal("hours", firstPending); // primeira na ordem que não está feita
    }

    [Fact]
    public void Normalize_ignores_unknown_ids_and_non_confirmable_confirmations()
    {
        var (confirmed, done, _, _) = OnboardingProgress.Normalize(new SaveOnboardingRequest(
            Confirmed: ["pix", "hours", "etapa-futura"],   // pix é detectada pelo painel, não confirmada à mão
            Done: ["map", "etapa-futura", "<script>", ""],
            Total: 11));

        Assert.Equal(["map"], done);
        Assert.Equal(["hours"], confirmed);
    }

    [Fact]
    public void Normalize_clamps_total_and_reports_completion()
    {
        var all = OnboardingProgress.Steps.ToList();
        var (_, done, total, firstPending) = OnboardingProgress.Normalize(new SaveOnboardingRequest(null, all, Total: 3));

        Assert.Equal(all.Count, done.Count);
        Assert.Equal(all.Count, total);       // nunca menor que o número de etapas feitas
        Assert.Null(firstPending);            // tudo feito

        var (_, _, huge, _) = OnboardingProgress.Normalize(new SaveOnboardingRequest(null, null, Total: 9999));
        Assert.Equal(OnboardingProgress.MaxTotal, huge);
    }

    [Fact]
    public void Normalize_with_empty_body_points_to_first_step()
    {
        var (confirmed, done, total, firstPending) = OnboardingProgress.Normalize(new SaveOnboardingRequest(null, null, null));
        Assert.Empty(confirmed);
        Assert.Empty(done);
        Assert.Equal(OnboardingProgress.Steps.Count, total);
        Assert.Equal("map", firstPending);
    }

    [Fact]
    public void Split_and_join_round_trip_through_the_stored_csv()
    {
        var csv = OnboardingProgress.Join(["map", "pix"]);
        Assert.Equal("map,pix", csv);
        Assert.Equal(["map", "pix"], OnboardingProgress.Split(csv));
        Assert.Empty(OnboardingProgress.Split(null));
        Assert.Equal(["map"], OnboardingProgress.Split("map,desconhecida,,"));
    }

    [Fact]
    public async Task Without_database_reports_disabled_and_accepts_save_as_noop()
    {
        var service = new StoreOnboardingService(new ServiceCollection().BuildServiceProvider(), TimeProvider.System);

        var state = await service.GetAsync(7);
        Assert.False(state.Enabled);
        Assert.Empty(state.Done);

        var saved = await service.SaveAsync(7, new SaveOnboardingRequest(["hours"], ["map"], 11));
        Assert.Equal(ServiceStatus.Ok, saved.Status);
        Assert.False(saved.Value!.Enabled); // o painel segue só com o navegador

        Assert.Empty(await service.LoadAllAsync());
    }

    [Fact]
    public async Task Save_requires_a_store()
    {
        var service = new StoreOnboardingService(new ServiceCollection().BuildServiceProvider(), TimeProvider.System);
        var result = await service.SaveAsync(0, new SaveOnboardingRequest(null, null, null));
        Assert.Equal(ServiceStatus.Invalid, result.Status);
    }
}
