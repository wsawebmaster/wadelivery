using System.Net;
using Catalog.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Catalog.Api.Tests;

/// <summary>Aviso ao dono quando uma loja se cadastra: conteúdo sem dados pessoais e escolha do canal.</summary>
public class NewStoreNotifierTests
{
    /// <param name="configured">SMTP com servidor e remetente.</param>
    /// <param name="enabled">Email:Enabled (e-mails aos lojistas).</param>
    private sealed class FakeEmail(bool configured, bool enabled = false) : IEmailSender
    {
        public bool IsEnabled => enabled && configured;
        public bool IsConfigured => configured;
        public List<(EmailMessage Message, bool Internal)> Calls { get; } = [];
        public IEnumerable<EmailMessage> Sent => Calls.Select(c => c.Message);
        public Task<bool> SendAsync(EmailMessage message, CancellationToken ct = default, bool internalNotice = false)
        {
            Calls.Add((message, internalNotice));
            return Task.FromResult(true);
        }
    }

    private sealed class FakeHandler(HttpStatusCode status, bool throws = false) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            if (throws) throw new HttpRequestException("rede fora");
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }

    private sealed class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static NewStoreNotice Notice() => new(7, "Burger <Top>\nlinha 2", "burger-top", "hamburgueria",
        "São Paulo", "SP", "Essencial", false, "instagram");

    private static NewStoreNotifier Build(Dictionary<string, string?> cfg, FakeEmail email, HttpMessageHandler handler) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(cfg).Build(), new FakeFactory(handler), email,
            NullLogger<NewStoreNotifier>.Instance);

    [Fact]
    public void Text_has_store_data_and_no_personal_data()
    {
        var text = NewStoreNotifier.BuildText(Notice(), "https://wadelivery.com.br/");

        Assert.Contains("Burger <Top>linha 2", text);          // uma linha só, sem controle
        Assert.Contains("Segmento: hamburgueria", text);
        Assert.Contains("Plano: Essencial", text);
        Assert.Contains("Cidade: São Paulo/SP", text);
        Assert.Contains("Origem: instagram", text);
        Assert.Contains("Painel: https://wadelivery.com.br/admin/lojas", text);
        Assert.DoesNotContain("@", text);                       // nada de e-mail do dono
        Assert.DoesNotContain("senha", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Text_marks_used_trial_and_missing_origin()
    {
        var n = Notice() with { TrialDenied = true, Origin = null, Plan = "Crescimento", City = null, State = null };
        var text = NewStoreNotifier.BuildText(n, null);

        Assert.Contains("Crescimento (teste já usado)", text);
        Assert.Contains("Origem: direto", text);
        Assert.DoesNotContain("Cidade:", text);
        Assert.DoesNotContain("Painel:", text);
    }

    [Fact]
    public void Long_name_is_truncated()
    {
        var text = NewStoreNotifier.BuildText(Notice() with { Name = new string('a', 500) }, null);
        Assert.DoesNotContain(new string('a', 81), text);
    }

    [Fact]
    public async Task Disabled_does_nothing()
    {
        var handler = new FakeHandler(HttpStatusCode.OK);
        var email = new FakeEmail(true);
        var n = Build(new() { ["Notify:Telegram:BotToken"] = "t", ["Notify:Telegram:ChatId"] = "1", ["Notify:Email:To"] = "a@b.com" }, email, handler);

        Assert.False(await n.NotifyAsync(Notice(), default));
        Assert.Equal(0, handler.Calls);
        Assert.Empty(email.Sent);
    }

    [Fact]
    public async Task Telegram_and_email_are_both_sent()
    {
        var handler = new FakeHandler(HttpStatusCode.OK);
        var email = new FakeEmail(true);
        var n = Build(new() { ["Notify:Enabled"] = "true", ["Notify:Telegram:BotToken"] = "t", ["Notify:Telegram:ChatId"] = "1", ["Notify:Email:To"] = "a@b.com" }, email, handler);

        Assert.True(await n.NotifyAsync(Notice(), default));
        Assert.Equal(1, handler.Calls);
        var call = Assert.Single(email.Calls);
        Assert.Equal("a@b.com", call.Message.To);
        Assert.True(call.Internal);   // aviso interno: não depende de Email:Enabled
    }

    [Fact]
    public async Task Email_notice_works_with_Email_Enabled_off_but_needs_smtp()
    {
        // SMTP configurado, Email:Enabled desligado (sem e-mails aos lojistas): o aviso interno sai.
        var configured = new FakeEmail(configured: true, enabled: false);
        var n = Build(new() { ["Notify:Enabled"] = "true", ["Notify:Email:To"] = "a@b.com" }, configured, new FakeHandler(HttpStatusCode.OK));
        Assert.True(await n.NotifyAsync(Notice(), default));
        Assert.Single(configured.Sent);

        // Sem SMTP: nada é tentado.
        var missing = new FakeEmail(configured: false);
        var none = Build(new() { ["Notify:Enabled"] = "true", ["Notify:Email:To"] = "a@b.com" }, missing, new FakeHandler(HttpStatusCode.OK));
        Assert.False(await none.NotifyAsync(Notice(), default));
        Assert.Empty(missing.Calls);
    }

    [Theory]
    [InlineData(false)]   // Telegram recusa (token inválido)
    [InlineData(true)]    // rede fora
    public async Task Telegram_failure_still_sends_email(bool throws)
    {
        var handler = new FakeHandler(HttpStatusCode.Unauthorized, throws);
        var email = new FakeEmail(true);
        var n = Build(new() { ["Notify:Enabled"] = "true", ["Notify:Telegram:BotToken"] = "t", ["Notify:Telegram:ChatId"] = "1", ["Notify:Email:To"] = "dono@x.com" }, email, handler);

        Assert.True(await n.NotifyAsync(Notice(), default));
        var sent = Assert.Single(email.Sent);
        Assert.Equal("dono@x.com", sent.To);
        Assert.Contains("Burger <Top>linha 2", sent.Subject);
        Assert.Contains("Burger &lt;Top&gt;", sent.Html);
    }

    [Fact]
    public async Task Without_telegram_uses_email_and_without_any_channel_returns_false()
    {
        var email = new FakeEmail(true);
        var n = Build(new() { ["Notify:Enabled"] = "true", ["Notify:Email:To"] = "dono@x.com" }, email, new FakeHandler(HttpStatusCode.OK));
        Assert.True(await n.NotifyAsync(Notice(), default));
        Assert.Single(email.Sent);

        var none = Build(new() { ["Notify:Enabled"] = "true" }, new FakeEmail(false), new FakeHandler(HttpStatusCode.OK));
        Assert.False(await none.NotifyAsync(Notice(), default));
    }
}
