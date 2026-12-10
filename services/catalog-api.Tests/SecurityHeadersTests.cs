using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Catalog.Api.Tests;

/// <summary>
/// Garante que toda resposta da API leva os cabeçalhos de segurança do middleware global,
/// inclusive as rotas que não passam por autenticação (health, catálogo público).
/// </summary>
public class SecurityHeadersTests : IAsyncLifetime
{
    private const string TestKey = "chave-de-teste-com-tamanho-suficiente-para-hs256-123456";

    private WebApplicationFactory<Program>? _factory;
    private HttpClient? _client;
    private string _tempDir = "";

    public Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "catalog-api-headers", Guid.NewGuid().ToString("N"));
        var dataDir = Path.Combine(_tempDir, "data");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(Path.Combine(_tempDir, "uploads"));

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Persistence", "Json");
            builder.UseSetting("Data:Root", dataDir);
            builder.UseSetting("Data:PlatformStoresPath", Path.Combine(dataDir, "platform-stores.json"));
            builder.UseSetting("Data:UploadsRoot", Path.Combine(_tempDir, "uploads"));
            builder.UseSetting("Jwt:Key", TestKey);
            builder.UseSetting("Security:AllowInsecureDefaults", "true");
        });
        _client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        _factory?.Dispose();
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // melhor esforço
        }
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Health_response_carries_security_headers()
    {
        var response = await _client!.GetAsync("/api/v1/health");

        response.EnsureSuccessStatusCode();
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Equal("DENY", Header(response, "X-Frame-Options"));
        Assert.Equal("no-referrer", Header(response, "Referrer-Policy"));
        Assert.Equal("camera=(), microphone=(), geolocation=(), usb=()", Header(response, "Permissions-Policy"));
    }

    [Fact]
    public async Task Not_found_response_carries_security_headers()
    {
        // 404 também passa pelo middleware: nenhuma resposta escapa dos cabeçalhos.
        var response = await _client!.GetAsync("/api/v1/rota-que-nao-existe");

        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("DENY", Header(response, "X-Frame-Options"));
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
    }

    private static string? Header(HttpResponseMessage response, string name)
    {
        Assert.True(response.Headers.TryGetValues(name, out var values), $"Cabeçalho {name} ausente.");
        return values.FirstOrDefault();
    }
}
