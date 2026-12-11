using System.Net;
using System.Text.Json;
using Catalog.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Catalog.Api.Tests;

/// <summary>Envio pela API do Brevo (HTTPS), usado onde o SMTP de saída é bloqueado (Railway fora do plano Pro).</summary>
public class BrevoEmailSenderTests
{
    private sealed class FakeHandler(HttpStatusCode status, bool throws = false) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Calls { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request, body));
            if (throws) throw new HttpRequestException("rede fora");
            return new HttpResponseMessage(status) { Content = new StringContent("{\"message\":\"erro\"}") };
        }
    }

    private sealed class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static SmtpEmailSender Sender(Dictionary<string, string?> cfg, HttpMessageHandler handler) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(cfg).Build(), NullLogger<SmtpEmailSender>.Instance, new FakeFactory(handler));

    private static readonly EmailMessage Message = new("dono@loja.com.br", "Assunto ç", "<p>Olá</p>", "Olá");

    private static Dictionary<string, string?> BrevoConfig(bool enabled = true) => new()
    {
        ["Email:Enabled"] = enabled ? "true" : "false",
        ["Email:From"] = "wadelivery.com.br@gmail.com",
        ["Email:FromName"] = "WaDelivery",
        ["Email:Brevo:ApiKey"] = "xkeysib-teste",
        // SMTP também preenchido: com a chave do Brevo, ele é ignorado.
        ["Email:Smtp:Host"] = "smtp.gmail.com",
    };

    [Fact]
    public void Brevo_key_alone_with_sender_counts_as_configured()
    {
        var handler = new FakeHandler(HttpStatusCode.Created);
        var only = Sender(new() { ["Email:From"] = "a@b.com", ["Email:Brevo:ApiKey"] = "k" }, handler);
        Assert.True(only.IsConfigured);
        Assert.True(only.UsesBrevo);
        Assert.False(only.IsEnabled);   // Email:Enabled continua decidindo os e-mails aos lojistas

        Assert.False(Sender(new() { ["Email:Brevo:ApiKey"] = "k" }, handler).IsConfigured);   // sem remetente
        Assert.False(Sender(new() { ["Email:From"] = "a@b.com", ["Email:Smtp:Host"] = "smtp.x" }, handler).UsesBrevo);
    }

    [Fact]
    public async Task Sends_through_the_brevo_api_with_key_header_and_payload()
    {
        var handler = new FakeHandler(HttpStatusCode.Created);
        var sender = Sender(BrevoConfig(), handler);

        Assert.True(await sender.SendAsync(Message));

        var (request, body) = Assert.Single(handler.Calls);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(SmtpEmailSender.BrevoSendUrl, request.RequestUri!.ToString());
        Assert.Equal("xkeysib-teste", request.Headers.GetValues("api-key").Single());
        Assert.DoesNotContain("xkeysib", request.RequestUri.ToString());   // a chave nunca vai na URL

        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        Assert.Equal("wadelivery.com.br@gmail.com", root.GetProperty("sender").GetProperty("email").GetString());
        Assert.Equal("WaDelivery", root.GetProperty("sender").GetProperty("name").GetString());
        Assert.Equal("dono@loja.com.br", root.GetProperty("to")[0].GetProperty("email").GetString());
        Assert.Equal("Assunto ç", root.GetProperty("subject").GetString());
        Assert.Equal("<p>Olá</p>", root.GetProperty("htmlContent").GetString());
        Assert.Equal("Olá", root.GetProperty("textContent").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, false)]   // chave inválida
    [InlineData(HttpStatusCode.BadRequest, false)]     // remetente não validado no Brevo
    [InlineData(HttpStatusCode.OK, true)]              // rede fora
    public async Task Failure_returns_false_without_throwing(HttpStatusCode status, bool throws)
    {
        var sender = Sender(BrevoConfig(), new FakeHandler(status, throws));
        Assert.False(await sender.SendAsync(Message));
    }

    [Fact]
    public async Task Disabled_sends_only_internal_notices()
    {
        var handler = new FakeHandler(HttpStatusCode.Created);
        var sender = Sender(BrevoConfig(enabled: false), handler);

        Assert.False(await sender.SendAsync(Message));                       // e-mail ao lojista: desligado
        Assert.Empty(handler.Calls);
        Assert.True(await sender.SendAsync(Message, internalNotice: true));  // aviso interno: sai
        Assert.Single(handler.Calls);
    }
}
