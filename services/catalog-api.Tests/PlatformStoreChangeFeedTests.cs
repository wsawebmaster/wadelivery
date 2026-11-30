using Catalog.Api.Platform.Stores;

namespace Catalog.Api.Tests;

/// <summary>Assinatura da lista de lojas usada na atualização em tempo real do painel Dev.</summary>
public class PlatformStoreChangeFeedTests
{
    private static readonly DateTime T = new(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Stamp_changes_when_a_store_is_created_updated_deleted_or_accessed()
    {
        var baseStamp = PlatformStoreChangeFeed.Build(3, T, T, null, null).Stamp;

        Assert.Equal(baseStamp, PlatformStoreChangeFeed.Build(3, T, T, null, null).Stamp);
        Assert.NotEqual(baseStamp, PlatformStoreChangeFeed.Build(4, T, T.AddSeconds(1), null, null).Stamp);   // criada
        Assert.NotEqual(baseStamp, PlatformStoreChangeFeed.Build(3, T.AddSeconds(1), T, null, null).Stamp);   // alterada
        Assert.NotEqual(baseStamp, PlatformStoreChangeFeed.Build(3, T, T, T.AddSeconds(1), null).Stamp);      // excluída
        Assert.NotEqual(baseStamp, PlatformStoreChangeFeed.Build(2, T, T, null, null).Stamp);                 // apagada de vez
        Assert.NotEqual(baseStamp, PlatformStoreChangeFeed.Build(3, T, T, null, T.AddSeconds(1)).Stamp);      // dono acessou
    }

    [Fact]
    public void Last_change_is_the_latest_of_created_updated_and_deleted()
    {
        var dto = PlatformStoreChangeFeed.Build(2, T, T.AddMinutes(5), T.AddMinutes(1), T.AddHours(1));
        Assert.Equal(T.AddMinutes(5), dto.LastChangeAt);
        Assert.Equal(2, dto.Count);
    }
}
