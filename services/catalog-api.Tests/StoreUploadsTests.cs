using Catalog.Api;
using Catalog.Api.Services;
using Microsoft.AspNetCore.Http;

namespace Catalog.Api.Tests;

/// <summary>Arquivos enviados por loja: pastas, troca (apaga o anterior) e remoção da loja.</summary>
public sealed class StoreUploadsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wa-uploads-" + Guid.NewGuid().ToString("N"));

    public StoreUploadsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* temporário */ }
    }

    private string Touch(string relativeUrl)
    {
        var path = Path.Combine(new[] { _root }.Concat(relativeUrl.Split('/', StringSplitOptions.RemoveEmptyEntries).Skip(1)).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    private static IFormFile FakeFile()
    {
        var bytes = new byte[] { 1, 2, 3 };
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "icone.png");
    }

    [Fact]
    public void Folders_use_the_store_slug_and_fall_back_to_the_old_place_without_it()
    {
        Assert.Equal("stores/assaidovava", StoreUploads.StoreFolder("Assaidovava"));
        Assert.Equal("stores/assaidovava/products", StoreUploads.ProductsFolder("assaidovava"));
        Assert.Null(StoreUploads.StoreFolder(null));
        Assert.Null(StoreUploads.StoreFolder("../fabin"));
        Assert.Equal("products", StoreUploads.ProductsFolder(null));
    }

    [Fact]
    public async Task Save_goes_to_the_store_folder_or_to_the_root_without_slug()
    {
        var withSlug = await StoreUploads.SaveAsync(FakeFile(), _root, "loja-a", "icon", ".png", default);
        Assert.StartsWith("/uploads/stores/loja-a/icon-", withSlug);
        Assert.True(File.Exists(Path.Combine(_root, "stores", "loja-a", Path.GetFileName(withSlug))));

        var withoutSlug = await StoreUploads.SaveAsync(FakeFile(), _root, null, "icon", ".png", default);
        Assert.Matches("^/uploads/icon-[0-9a-f]{32}\\.png$", withoutSlug);
    }

    [Fact]
    public void Replaced_file_of_the_same_store_is_deleted()
    {
        var old = "/uploads/stores/loja-a/icon-" + Guid.NewGuid().ToString("N") + ".png";
        var path = Touch(old);
        Assert.True(StoreUploads.DeleteReplaced(old, "/uploads/stores/loja-a/icon-novo.png", "loja-a", _root));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Old_root_logo_or_icon_is_deleted_when_the_store_is_known()
    {
        var old = "/uploads/logo-" + Guid.NewGuid().ToString("N") + ".jpg";
        var path = Touch(old);
        Assert.True(StoreUploads.DeleteReplaced(old, null, "loja-a", _root));
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData("/uploads/stores/loja-b/icon-1.png")] // outra loja
    [InlineData("/uploads/products/x-burger.webp")]    // pasta compartilhada antiga
    [InlineData("/uploads/fabin-logo.png")]             // arquivo da raiz fora do padrão logo-/icon-{guid}
    [InlineData("https://exemplo.com/logo.png")]        // endereço externo
    public void Files_that_are_not_from_this_store_are_kept(string oldUrl)
    {
        var path = oldUrl.StartsWith("/uploads/") ? Touch(oldUrl) : null;
        Assert.False(StoreUploads.DeleteReplaced(oldUrl, null, "loja-a", _root));
        if (path is not null) Assert.True(File.Exists(path));
    }

    [Fact]
    public void Nothing_is_deleted_without_slug_or_when_the_file_is_still_in_use()
    {
        var old = "/uploads/stores/loja-a/logo-" + Guid.NewGuid().ToString("N") + ".png";
        var path = Touch(old);
        Assert.False(StoreUploads.DeleteReplaced(old, null, null, _root));            // fronts antigos da Fabin
        Assert.False(StoreUploads.DeleteReplaced(old, null, "loja-a", _root, old));   // ainda usado (ex.: ícone = logo)
        Assert.False(StoreUploads.DeleteReplaced(old, old, "loja-a", _root));         // não mudou
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Store_folders_are_removed_and_nothing_outside_uploads_stores()
    {
        var platformId = Guid.NewGuid();
        Touch("/uploads/stores/loja-a/products/exemplo-loja-a-x.webp");
        Touch($"/uploads/stores/{platformId:N}/logo-1.png");
        var other = Touch("/uploads/stores/loja-b/logo-1.png");
        var shared = Touch("/uploads/products/outra.webp");

        Assert.Equal(2, StoreUploads.DeleteStoreFolders(_root, "loja-a", platformId));
        Assert.False(Directory.Exists(Path.Combine(_root, "stores", "loja-a")));
        Assert.False(Directory.Exists(Path.Combine(_root, "stores", platformId.ToString("N"))));
        Assert.True(File.Exists(other));
        Assert.True(File.Exists(shared));

        Assert.Equal(0, StoreUploads.DeleteStoreFolders(_root, "..", null));
        Assert.True(Directory.Exists(_root));
    }

    [Fact]
    public async Task Product_photo_is_saved_in_the_store_products_folder()
    {
        await using var png = PngOnePixel();
        var url = await ImageStorage.SaveProductPhotoAsync(png, _root, "exemplo-loja-a-pizza", default,
            folder: StoreUploads.ProductsFolder("loja-a"));
        Assert.StartsWith("/uploads/stores/loja-a/products/exemplo-loja-a-pizza", url);
        Assert.True(SampleCatalog.IsSampleProduct("Pizza", url));

        await using var png2 = PngOnePixel();
        var invalid = await ImageStorage.SaveProductPhotoAsync(png2, _root, "x", default, folder: "stores/../products");
        Assert.StartsWith("/uploads/products/", invalid);
    }

    [Fact]
    public void Platform_upload_only_deletes_its_own_logo_never_the_store_logo()
    {
        var id = Guid.NewGuid();
        Assert.True(Catalog.Api.Platform.Media.PlatformMediaService.IsPlatformOwnedFile($"/uploads/stores/{id:N}/logo-1.png", id));
        Assert.False(Catalog.Api.Platform.Media.PlatformMediaService.IsPlatformOwnedFile("/uploads/stores/acai-do-vava/logo-1.png", id));
        Assert.False(Catalog.Api.Platform.Media.PlatformMediaService.IsPlatformOwnedFile("/uploads/logo-3cb4813e3aca4566945f1c72209f366d.jpg", id));
        Assert.False(Catalog.Api.Platform.Media.PlatformMediaService.IsPlatformOwnedFile($"/uploads/stores/{id:N}/../acai-do-vava/logo.png", id));
        Assert.False(Catalog.Api.Platform.Media.PlatformMediaService.IsPlatformOwnedFile(null, id));
    }

    private static MemoryStream PngOnePixel() => new(Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg=="));
}
