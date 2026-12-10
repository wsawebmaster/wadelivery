using System.Text.Json.Nodes;
using Catalog.Api.Platform.Backup;

namespace Catalog.Api.Tests;

/// <summary>Backup das lojas do remoto para o local (Ferramentas de /admin/lojas).</summary>
public class PlatformBackupRulesTests
{
    private const string Remote = "https://api.wadelivery.example/api/v1/";

    [Theory]
    [InlineData("https://x.example/api/v1/", "https://x.example")]
    [InlineData(" https://x.example/ ", "https://x.example")]
    [InlineData(null, "")]
    public void NormalizeRoot_strips_api_prefix_and_slash(string? input, string expected) =>
        Assert.Equal(expected, PlatformBackupRules.NormalizeRoot(input));

    [Theory]
    [InlineData("https://api.exemplo.com/api/v1", true)]
    [InlineData("http://localhost:5100", true)]
    [InlineData("http://172.18.0.1:55100", true)]
    [InlineData("http://192.168.0.10:5100", true)]
    [InlineData("http://172.32.0.1:5100", false)]
    [InlineData("http://api.exemplo.com", false)]
    [InlineData("ftp://api.exemplo.com", false)]
    [InlineData("", false)]
    public void Dev_login_only_travels_encrypted_or_inside_the_private_network(string url, bool expected) =>
        Assert.Equal(expected, PlatformBackupRules.IsSafeRemoteAddress(url));

    [Fact]
    public void Own_backend_needs_credentials_and_a_different_address()
    {
        Assert.True(PlatformBackupRules.HasOwnBackend("https://fabin.example/api/v1/", true, Remote));
        Assert.False(PlatformBackupRules.HasOwnBackend("https://fabin.example/api/v1/", false, Remote));
        Assert.False(PlatformBackupRules.HasOwnBackend("https://API.wadelivery.example", true, Remote));
        Assert.False(PlatformBackupRules.HasOwnBackend("", true, Remote));
    }

    [Fact]
    public void Match_prefers_same_record_then_slug_then_orphan_store()
    {
        var id = Guid.NewGuid();
        var other = Guid.NewGuid();
        var local = new List<BackupIndexRow>
        {
            new(id, 7, "lanches"),
            new(other, 9, "pizza", "https://fabin.example/api/v1/", true),
        };
        var bySlug = new Dictionary<string, int> { ["lanches"] = 7, ["pizza"] = 9, ["acai"] = 12 };

        var byId = PlatformBackupRules.Match(new BackupIndexRow(id, 3, "outro"), local, bySlug, Remote);
        Assert.Equal((id, 7, "id", false), (byId.PlatformId!.Value, byId.StoreId!.Value, byId.By, byId.OwnBackend));

        var bySlugMatch = PlatformBackupRules.Match(new BackupIndexRow(Guid.NewGuid(), 1, "PIZZA"), local, bySlug, Remote);
        Assert.Equal(other, bySlugMatch.PlatformId);
        Assert.Equal("slug", bySlugMatch.By);
        Assert.True(bySlugMatch.OwnBackend);

        var orphan = PlatformBackupRules.Match(new BackupIndexRow(Guid.NewGuid(), 4, "acai"), local, bySlug, Remote);
        Assert.Null(orphan.PlatformId);
        Assert.Equal(12, orphan.StoreId);

        var none = PlatformBackupRules.Match(new BackupIndexRow(Guid.NewGuid(), 5, "nova"), local, bySlug, Remote);
        Assert.Null(none.PlatformId);
        Assert.Null(none.StoreId);
        Assert.Null(none.By);
    }

    [Fact]
    public void Upload_paths_keep_only_safe_files_from_the_remote()
    {
        var text = """
            {"LogoUrl":"/uploads/stores/lanches/logo-1.png","ImageUrl":"https://api.wadelivery.example/uploads/stores/lanches/products/a.jpg",
             "x":"https://outro.example/uploads/b.jpg","y":"/uploads/../segredo.txt","z":"/uploads/stores/lanches/","w":"/uploads/stores/lanches/logo-1.png"}
            """;
        Assert.Equal(
            ["stores/lanches/logo-1.png", "stores/lanches/products/a.jpg"],
            PlatformBackupRules.UploadPaths(text, Remote));
    }

    [Fact]
    public void Compare_table_uses_order_number_and_ignores_local_ids()
    {
        var local = new List<JsonObject>
        {
            new() { ["Id"] = 1, ["OrderId"] = "WA-1", ["StoreId"] = 7, ["Status"] = "Delivered" },
            new() { ["Id"] = 2, ["OrderId"] = "WA-2", ["StoreId"] = 7, ["Status"] = "Created" },
            new() { ["Id"] = 3, ["OrderId"] = "WA-LOCAL", ["StoreId"] = 7, ["Status"] = "Created" },
        };
        var remote = new List<JsonObject>
        {
            new() { ["Id"] = 90, ["OrderId"] = "WA-1", ["StoreId"] = 2, ["Status"] = "Delivered" },
            new() { ["Id"] = 91, ["OrderId"] = "WA-2", ["StoreId"] = 2, ["Status"] = "Cancelled" },
            new() { ["Id"] = 92, ["OrderId"] = "WA-3", ["StoreId"] = 2, ["Status"] = "Created", ["NovaColuna"] = "x" },
        };

        var diff = PlatformBackupRules.CompareTable("orders", local, remote);

        Assert.Equal(new BackupTableDiff("orders", 3, 3, OnlyLocal: 1, OnlyRemote: 1, Changed: 1), diff);
    }

    [Fact]
    public void Platform_diffs_skip_connection_fields_and_show_billing_changes()
    {
        var local = new JsonObject { ["Id"] = "a", ["Plan"] = "essencial", ["NextDueAt"] = "2026-12-10", ["BackPassword"] = "x", ["UpdatedAt"] = "1" };
        var remote = new JsonObject { ["Id"] = "b", ["Plan"] = "crescimento", ["NextDueAt"] = "2026-12-10", ["BackPassword"] = "y", ["UpdatedAt"] = "2" };

        var diffs = PlatformBackupRules.PlatformDiffs(local, remote);

        Assert.Equal([new BackupFieldDiff("Plan", "essencial", "crescimento")], diffs);
        Assert.Equal(2, PlatformBackupRules.PlatformDiffs(null, remote).Count); // loja nova: tudo que não é ignorado
    }

    [Fact]
    public void Store_diffs_show_store_settings_with_prefix()
    {
        var local = new JsonObject { ["Id"] = 46, ["StoreName"] = "Nome alterado no local", ["MinOrder"] = 10 };
        var remote = new JsonObject { ["Id"] = 2, ["StoreName"] = "Loja Remota", ["MinOrder"] = 10 };

        Assert.Equal([new BackupFieldDiff("Loja.StoreName", "Nome alterado no local", "Loja Remota")], PlatformBackupRules.StoreDiffs(local, remote));
        Assert.Empty(PlatformBackupRules.StoreDiffs(local, null));
    }

    [Fact]
    public void Payments_summary_counts_all_and_sums_only_not_reversed()
    {
        const string json = """
            [{"paidAt":"2026-11-05T12:00:00Z","amount":150},
             {"paidAt":"2026-12-01T12:00:00Z","amount":100,"reversedAt":"2026-12-01T13:00:00Z"},
             {"paidAt":"2026-12-02T12:00:00Z","amount":100.5,"reversedAt":null}]
            """;
        Assert.Equal((3, 250.5m), PlatformBackupRules.PaymentsSummary(json));
        Assert.Equal((0, 0m), PlatformBackupRules.PaymentsSummary("não é json"));
        Assert.Equal((0, 0m), PlatformBackupRules.PaymentsSummary(null));
    }

    [Fact]
    public void Machine_columns_never_include_billing()
    {
        foreach (var col in new[] { "PaymentsJson", "NextDueAt", "MonthlyFee", "Plan", "GatewaySubscriptionId" })
            Assert.DoesNotContain(col, PlatformBackupRules.MachineColumns);
        Assert.Contains("BackPassword", PlatformBackupRules.MachineColumns);
    }
}
