using System.Net;
using System.Text;
using Catalog.Api;
using Catalog.Api.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Catalog.Api.Tests;

public class StockPhotoServiceTests
{
    private const string PexelsSearch = """
        {"photos":[{"id":101,"width":4000,"height":3000,"url":"https://www.pexels.com/photo/101/","photographer":"Ana","photographer_url":"https://www.pexels.com/@ana",
          "src":{"medium":"https://images.pexels.com/photos/101/m.jpeg","large":"https://images.pexels.com/photos/101/l.jpeg"}},
          {"id":102,"width":10,"height":10,"src":{"medium":"https://evil.example.com/x.jpeg"}}],
         "next_page":"https://api.pexels.com/v1/search?page=2"}
        """;

    private const string UnsplashSearch = """
        {"total_pages":1,"results":[{"id":"abc_D-1","width":3000,"height":2000,
          "urls":{"small":"https://images.unsplash.com/photo-1?w=400","regular":"https://images.unsplash.com/photo-1?w=1080"},
          "links":{"html":"https://unsplash.com/photos/abc_D-1","download_location":"https://api.unsplash.com/photos/abc_D-1/download"},
          "user":{"name":"Bruno","links":{"html":"https://unsplash.com/@bruno"}}}]}
        """;

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private sealed class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private const string PixabaySearch = """
        {"total":40,"totalHits":40,"hits":[{"id":555,"pageURL":"https://pixabay.com/photos/coxinha-555/","imageWidth":1920,"imageHeight":1280,
          "webformatURL":"https://pixabay.com/get/abc_640.jpg","largeImageURL":"https://pixabay.com/get/abc_1280.jpg","user":"Carla","user_id":77},
          {"id":556,"webformatURL":"https://evil.example.com/x.jpg","user":"X","user_id":1}]}
        """;

    private static StockPhotoService Create(FakeHandler handler, string? pexels = "pk", string? unsplash = "uk", string? pixabay = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ImageSearch:PexelsApiKey"] = pexels,
            ["ImageSearch:UnsplashAccessKey"] = unsplash,
            ["ImageSearch:PixabayApiKey"] = pixabay
        }).Build();
        return new StockPhotoService(new FakeFactory(handler), config, new MemoryCache(new MemoryCacheOptions()));
    }

    private static byte[] Jpeg()
    {
        using var img = new Image<Rgba32>(40, 30);
        img.Mutate(x => x.BackgroundColor(Color.OrangeRed));
        using var ms = new MemoryStream();
        img.SaveAsJpeg(ms);
        return ms.ToArray();
    }

    private static HttpResponseMessage Route(HttpRequestMessage req)
    {
        var url = req.RequestUri!.ToString();
        if (url.StartsWith("https://api.pexels.com/v1/search")) return Json(PexelsSearch);
        if (url.StartsWith("https://api.unsplash.com/search/photos")) return Json(UnsplashSearch);
        if (url.StartsWith("https://pixabay.com/api/?key=")) return Json(PixabaySearch);
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Search_with_unsplash_and_pixabay_interleaves_and_drops_unknown_hosts()
    {
        var handler = new FakeHandler(Route);
        var service = Create(handler, pexels: null, pixabay: "xk");

        var result = await service.SearchAsync("coxinha", 1, CancellationToken.None);

        Assert.True(service.PixabayEnabled);
        Assert.Equal(["unsplash", "pixabay"], result.Photos.Select(p => p.Source));
        var px = result.Photos[1];
        Assert.Equal("555", px.Id);
        Assert.Equal("Carla", px.Author);
        Assert.Equal("https://pixabay.com/users/Carla-77/", px.AuthorUrl);
        Assert.True(result.HasMore); // 40 resultados, 12 por página
        Assert.Contains(handler.Requests, r => r.RequestUri!.Query.Contains("key=xk") && r.RequestUri.Query.Contains("lang=pt"));
        Assert.DoesNotContain(handler.Requests, r => r.RequestUri!.Host == "api.pexels.com");
    }

    [Fact]
    public async Task Pixabay_download_refetches_by_id_and_retries_once_on_429()
    {
        var bytes = Jpeg();
        var calls = 0;
        var handler = new FakeHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.Contains("&id=555"))
                return ++calls == 1 ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) : Json(PixabaySearch);
            if (url == "https://pixabay.com/get/abc_1280.jpg")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) { Headers = { ContentType = new("image/jpeg") } } };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var service = Create(handler, pexels: null, unsplash: null, pixabay: "xk");

        var photo = await service.DownloadAsync("pixabay", "555", CancellationToken.None);

        Assert.NotNull(photo);
        Assert.Equal(bytes, photo!.Bytes);
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData("pixabay", "1234567", true)]
    [InlineData("pixabay", "abc", false)]
    [InlineData("pixabay", "../1", false)]
    public void Pixabay_ids_are_numeric(string source, string id, bool expected) =>
        Assert.Equal(expected, StockPhotoService.IsValidId(source, id));

    [Theory]
    [InlineData("https://pixabay.com/get/abc_640.jpg", true)]
    [InlineData("https://cdn.pixabay.com/photo/2020/01/01/x_150.jpg", true)]
    [InlineData("http://pixabay.com/get/abc.jpg", false)]
    [InlineData("https://pixabay.com.evil.com/x.jpg", false)]
    [InlineData("https://pixabay.com:8443/x.jpg", false)]
    [InlineData("https://images.unsplash.com/x.jpg", false)]
    public void Pixabay_images_only_from_pixabay_hosts(string url, bool expected) =>
        Assert.Equal(expected, StockPhotoService.IsAllowedImageUrl("pixabay", url));

    [Fact]
    public async Task Search_merges_both_sources_and_drops_unknown_hosts()
    {
        var handler = new FakeHandler(Route);
        var service = Create(handler);

        var result = await service.SearchAsync("hambúrguer", 1, CancellationToken.None);

        Assert.Equal(2, result.Photos.Count);
        Assert.Equal("pexels", result.Photos[0].Source);
        Assert.Equal("101", result.Photos[0].Id);
        Assert.Equal("Ana", result.Photos[0].Author);
        Assert.Equal("unsplash", result.Photos[1].Source);
        Assert.Contains("utm_source=", result.Photos[1].AuthorUrl);
        Assert.True(result.HasMore);
        Assert.Contains(handler.Requests, r => r.Headers.Authorization?.ToString() == "Client-ID uk");
    }

    [Fact]
    public async Task Search_without_key_skips_that_source()
    {
        var handler = new FakeHandler(Route);
        var service = Create(handler, unsplash: null);

        var result = await service.SearchAsync("pizza", 1, CancellationToken.None);

        Assert.True(service.Enabled);
        Assert.False(service.UnsplashEnabled);
        Assert.All(result.Photos, p => Assert.Equal("pexels", p.Source));
        Assert.DoesNotContain(handler.Requests, r => r.RequestUri!.Host == "api.unsplash.com");
    }

    [Fact]
    public async Task Search_failure_in_one_source_keeps_the_other()
    {
        var handler = new FakeHandler(req => req.RequestUri!.Host == "api.pexels.com"
            ? throw new HttpRequestException("fora do ar")
            : Route(req));
        var service = Create(handler);

        var result = await service.SearchAsync("pizza", 1, CancellationToken.None);

        Assert.Single(result.Photos);
        Assert.Equal("unsplash", result.Photos[0].Source);
    }

    [Fact]
    public async Task Search_is_cached()
    {
        var handler = new FakeHandler(Route);
        var service = Create(handler);

        await service.SearchAsync("Pizza", 1, CancellationToken.None);
        var calls = handler.Requests.Count;
        await service.SearchAsync("pizza ", 1, CancellationToken.None);

        Assert.Equal(calls, handler.Requests.Count);
    }

    [Fact]
    public async Task Download_refetches_metadata_by_id_and_registers_unsplash_download()
    {
        var bytes = Jpeg();
        var handler = new FakeHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url == "https://api.unsplash.com/photos/abc_D-1")
                return Json("""{"urls":{"regular":"https://images.unsplash.com/photo-1?w=1080"},"links":{"download_location":"https://api.unsplash.com/photos/abc_D-1/download"}}""");
            if (url == "https://api.unsplash.com/photos/abc_D-1/download") return Json("{}");
            if (url.StartsWith("https://images.unsplash.com/"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) { Headers = { { "Content-Type", "image/jpeg" } } } };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var service = Create(handler);

        var photo = await service.DownloadAsync("unsplash", "abc_D-1", CancellationToken.None);

        Assert.NotNull(photo);
        Assert.Equal(bytes, photo!.Bytes);
        Assert.Contains(handler.Requests, r => r.RequestUri!.AbsolutePath.EndsWith("/download"));
    }

    [Fact]
    public async Task Download_rejects_image_outside_allowed_host()
    {
        var handler = new FakeHandler(req => req.RequestUri!.Host == "api.pexels.com"
            ? Json("""{"src":{"large":"http://169.254.169.254/latest/meta-data"}}""")
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Jpeg()) });
        var service = Create(handler);

        var photo = await service.DownloadAsync("pexels", "101", CancellationToken.None);

        Assert.Null(photo);
        Assert.DoesNotContain(handler.Requests, r => r.RequestUri!.Host == "169.254.169.254");
    }

    [Fact]
    public async Task Download_rejects_oversized_file()
    {
        var big = new byte[StockPhotoService.MaxDownloadBytes + 1];
        var handler = new FakeHandler(req => req.RequestUri!.Host == "api.pexels.com"
            ? Json("""{"src":{"large":"https://images.pexels.com/photos/101/l.jpeg"}}""")
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(big) { Headers = { { "Content-Type", "image/jpeg" } } } });
        var service = Create(handler);

        Assert.Null(await service.DownloadAsync("pexels", "101", CancellationToken.None));
    }

    [Fact]
    public async Task Search_with_few_results_broadens_to_shorter_term_keeping_specific_first()
    {
        const string one = """{"total_pages":1,"results":[{"id":"especifica","urls":{"small":"https://images.unsplash.com/e"},"user":{"name":"A"}}]}""";
        var handler = new FakeHandler(req =>
        {
            var q = Uri.UnescapeDataString(System.Web.HttpUtility.ParseQueryString(req.RequestUri!.Query)["query"] ?? "");
            return string.Equals(q, "pizza calabresa", StringComparison.OrdinalIgnoreCase) ? Json(one) : Route(req);
        });
        var service = Create(handler, pexels: null);

        var result = await service.SearchAsync("Pizza  Calabresa", 1, CancellationToken.None);

        Assert.Equal("Pizza", result.BroadenedTo, ignoreCase: true);
        Assert.Equal("especifica", result.Photos[0].Id);
        Assert.Contains(result.Photos, p => p.Id == "abc_D-1");

        // Página 2 segue o termo ampliado
        await service.SearchAsync("pizza calabresa", 2, CancellationToken.None);
        Assert.Contains(handler.Requests, r => r.RequestUri!.Query.Contains("query=Pizza&page=2", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("pizza calabresa", "pizza")]
    [InlineData("suco de laranja", "suco")]
    [InlineData("x salada bacon", "x salada")]
    [InlineData("pizza", null)]
    public void DropLastWord_removes_last_word_and_dangling_prepositions(string input, string? expected) =>
        Assert.Equal(expected, StockPhotoService.DropLastWord(input));

    [Theory]
    [InlineData("pexels", "123", true)]
    [InlineData("pexels", "abc", false)]
    [InlineData("unsplash", "aB_-9", true)]
    [InlineData("unsplash", "../x", false)]
    [InlineData("google", "1", false)]
    public void IsValidId_only_accepts_known_sources_and_safe_ids(string source, string id, bool expected) =>
        Assert.Equal(expected, StockPhotoService.IsValidId(source, id));

    [Fact]
    public async Task KeepBackground_preserves_light_border_and_fills_square()
    {
        using var image = new Image<Rgba32>(1200, 600);
        image.Mutate(x => x.BackgroundColor(Color.White));
        using var ms = new MemoryStream();
        await image.SaveAsPngAsync(ms);
        var root = Path.Combine(Path.GetTempPath(), "catalog-tests", Guid.NewGuid().ToString("N"));
        try
        {
            ms.Position = 0;
            var url = await ImageStorage.SaveProductImageAsync(ms, root, CancellationToken.None, "Pizza", keepBackground: true);

            Assert.NotNull(url);
            using var saved = Image.Load<Rgba32>(Path.Combine(root, "products", Path.GetFileName(url!)));
            Assert.Equal(ImageStorage.ProductImageSize, saved.Width);
            Assert.Equal(ImageStorage.ProductImageSize, saved.Height);
            Assert.True(saved[0, 0].A > 250, "o fundo claro deve ser mantido");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
