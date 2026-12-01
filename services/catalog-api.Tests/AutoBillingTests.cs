using System.Net;
using System.Text;
using System.Text.Json;
using Catalog.Api.Data;
using Catalog.Api.Models;
using Catalog.Api.Platform.Payments;

namespace Catalog.Api.Tests;

public class AutoBillingTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 15, 0, 0, DateTimeKind.Utc);
    private static readonly IReadOnlySet<int> Protected = new HashSet<int> { 1 };
    private const string Cpf = "52998224725";

    private static PlatformStoreEntity Store(Action<PlatformStoreEntity>? change = null)
    {
        var s = new PlatformStoreEntity
        {
            Id = Guid.NewGuid(),
            Name = "Loja X",
            StoreId = 7,
            Plan = "essencial",
            MonthlyFee = 100,
            Courtesy = false,
            NextDueAt = Now.AddDays(3),
            PaymentStatus = "pending",
            BillingCycleMonths = 1,
            Cnpj = Cpf,
            PaymentsJson = "[]",
        };
        change?.Invoke(s);
        return s;
    }

    [Fact]
    public void Plano_pago_com_documento_cria_assinatura()
    {
        Assert.Equal(AutoBillingAction.Create, AutoBillingRules.Decide(Store(), Protected));
    }

    [Fact]
    public void Sem_documento_fica_pendente()
    {
        Assert.Equal(AutoBillingAction.NeedDocument, AutoBillingRules.Decide(Store(s => s.Cnpj = null), Protected));
        Assert.Equal(AutoBillingAction.NeedDocument, AutoBillingRules.Decide(Store(s => s.Cnpj = "11111111111"), Protected));
    }

    [Theory]
    [InlineData("protegida")]
    [InlineData("teste")]
    [InlineData("excluida")]
    [InlineData("desligada")]
    [InlineData("plano-antigo")]
    [InlineData("gratis")]
    public void Fora_da_cobranca_automatica_nao_faz_nada(string caso)
    {
        var s = Store(x =>
        {
            switch (caso)
            {
                case "protegida": x.StoreId = 1; break;
                case "teste": x.Plan = "starter"; x.Courtesy = true; x.CourtesyUntil = Now.AddDays(5); break;
                case "excluida": x.DeletedAt = Now; break;
                case "desligada": x.AutoBillingStatus = AutoBillingRules.StatusDisabled; break;
                case "plano-antigo": x.Plan = "basic"; break;
                case "gratis": x.MonthlyFee = 0; break;
            }
        });
        Assert.Equal(AutoBillingAction.None, AutoBillingRules.Decide(s, Protected));
    }

    [Fact]
    public void Plano_antigo_entra_quando_o_Dev_liga()
    {
        var s = Store(x => { x.Plan = "basic"; x.AutoBillingStatus = AutoBillingRules.StatusRequested; });
        Assert.Equal(AutoBillingAction.Create, AutoBillingRules.Decide(s, Protected));
    }

    [Fact]
    public void Mudanca_de_valor_ou_ciclo_atualiza_e_saida_cancela()
    {
        var s = Store(x => { x.GatewaySubscriptionId = "sub_1"; x.AutoBillingValue = 100; x.AutoBillingCycle = 1; x.AutoBillingStatus = "active"; });
        Assert.Equal(AutoBillingAction.None, AutoBillingRules.Decide(s, Protected));
        s.MonthlyFee = 150;
        Assert.Equal(AutoBillingAction.Update, AutoBillingRules.Decide(s, Protected));
        s.AutoBillingValue = 150;
        s.BillingCycleMonths = 3;
        Assert.Equal(AutoBillingAction.Update, AutoBillingRules.Decide(s, Protected));
        s.Plan = "starter";
        s.Courtesy = true;
        Assert.Equal(AutoBillingAction.Cancel, AutoBillingRules.Decide(s, Protected));
    }

    [Fact]
    public void Valor_com_ciclo_e_desconto()
    {
        var s = Store(x => { x.MonthlyFee = 150; x.BillingCycleMonths = 6; x.DiscountPercent = 10; });
        Assert.Equal(810m, AutoBillingRules.ValueFor(s));
        Assert.Equal("SEMIANNUALLY", AutoBillingRules.CycleFor(6));
        Assert.Equal("MONTHLY", AutoBillingRules.CycleFor(1));
        Assert.Equal("YEARLY", AutoBillingRules.CycleFor(12));
    }

    [Fact]
    public void Primeiro_vencimento_nunca_no_passado()
    {
        Assert.Equal(new DateOnly(2026, 12, 10), AutoBillingRules.FirstDueDate(Now.AddDays(-4), Now));
        Assert.Equal(new DateOnly(2026, 12, 20), AutoBillingRules.FirstDueDate(Now.AddDays(10), Now));
        Assert.Equal(new DateOnly(2026, 12, 10), AutoBillingRules.FirstDueDate(null, Now));
    }

    [Theory]
    [InlineData("https://sandbox.asaas.com/i/abc", true)]
    [InlineData("https://www.asaas.com/i/abc", true)]
    [InlineData("http://www.asaas.com/i/abc", false)]
    [InlineData("https://asaas.com.golpe.io/i/abc", false)]
    [InlineData("javascript:alert(1)", false)]
    public void Link_da_fatura_so_do_Asaas_em_https(string url, bool ok) =>
        Assert.Equal(ok, AutoBillingRules.SafeInvoiceUrl(url) is not null);

    [Fact]
    public void Pagamento_confirmado_lanca_uma_vez_e_desbloqueia()
    {
        var s = Store(x => { x.BillingBlocked = true; x.Active = false; x.NextDueAt = Now.AddDays(-8); x.PaymentStatus = "overdue"; x.NextInvoiceUrl = "https://www.asaas.com/i/1"; });
        var payments = new List<PlatformPaymentDto>();
        var paid = new GatewayPayment("pay_1", "RECEIVED", 100, "sub_1", BillingType: "PIX", PaymentDate: new DateOnly(2026, 12, 9), InvoiceUrl: "https://www.asaas.com/i/1");

        Assert.Equal(GatewayPaymentOutcome.Paid, AutoBillingRules.Apply(s, payments, paid, Now));
        var p = Assert.Single(payments);
        Assert.Equal("pay_1", p.ExternalId);
        Assert.Equal("asaas", p.Source);
        Assert.Equal("pix", p.Method);
        Assert.Equal(100m, p.Amount);
        Assert.False(s.BillingBlocked);
        Assert.True(s.Active);
        Assert.Equal("paid", s.PaymentStatus);
        Assert.Null(s.NextInvoiceUrl);

        // CONFIRMED + RECEIVED do cartão (ou webhook repetido): não lança de novo.
        Assert.Equal(GatewayPaymentOutcome.Duplicate, AutoBillingRules.Apply(s, payments, paid with { Status = "CONFIRMED" }, Now));
        Assert.Single(payments);
    }

    [Fact]
    public void Estorno_desfaz_o_lancamento_e_volta_o_vencimento()
    {
        var s = Store();
        var payments = new List<PlatformPaymentDto>();
        var paid = new GatewayPayment("pay_2", "CONFIRMED", 100, "sub_1", BillingType: "CREDIT_CARD");
        AutoBillingRules.Apply(s, payments, paid, Now);
        var dueAfterPayment = s.NextDueAt;

        Assert.Equal(GatewayPaymentOutcome.Reversed, AutoBillingRules.Apply(s, payments, paid with { Status = "REFUNDED" }, Now));
        Assert.NotNull(payments[0].ReversedAt);
        Assert.True(s.NextDueAt < dueAfterPayment);
        Assert.Equal(GatewayPaymentOutcome.None, AutoBillingRules.Apply(s, payments, paid with { Status = "REFUNDED" }, Now));
    }

    [Fact]
    public void Fatura_em_aberto_guarda_o_link_seguro()
    {
        var s = Store();
        var open = new GatewayPayment("pay_3", "PENDING", 100, "sub_1", InvoiceUrl: "https://www.asaas.com/i/3");
        Assert.Equal(GatewayPaymentOutcome.InvoiceUpdated, AutoBillingRules.Apply(s, [], open, Now));
        Assert.Equal("https://www.asaas.com/i/3", s.NextInvoiceUrl);
        Assert.Equal(GatewayPaymentOutcome.None, AutoBillingRules.Apply(s, [], open with { Id = "pay_4", InvoiceUrl = "https://golpe.com/i" }, Now));
        Assert.Equal("https://www.asaas.com/i/3", s.NextInvoiceUrl);
    }

    [Fact]
    public void Pagamento_manual_quita_as_cobrancas_em_aberto_mais_antigas()
    {
        GatewayPayment C(string id, string status, int day) => new(id, status, 100, "sub_1", DueDate: new DateOnly(2026, 12, day));
        var charges = new[] { C("pay_c", "PENDING", 20), C("pay_a", "OVERDUE", 5), C("pay_x", "RECEIVED", 1), C("pay_b", "PENDING", 10) };
        Assert.Equal(["pay_a"], AutoBillingRules.OpenChargesToSettle(charges, 1).Select(c => c.Id));
        Assert.Equal(["pay_a", "pay_b"], AutoBillingRules.OpenChargesToSettle(charges, 2).Select(c => c.Id));
        Assert.Empty(AutoBillingRules.OpenChargesToSettle([C("pay_x", "RECEIVED", 1)], 1));
    }

    [Fact]
    public void Cobranca_quitada_por_pagamento_manual_nao_entra_de_novo()
    {
        var s = Store();
        var payments = new List<PlatformPaymentDto>
        {
            new(Now, 200, null, "m1", "2026-12", 2, "pix", ExternalId: "pay_a,pay_b"),
        };
        Assert.Equal(["pay_a", "pay_b"], AutoBillingRules.ExternalIds(payments[0]));
        var inCash = new GatewayPayment("pay_b", "RECEIVED_IN_CASH", 100, "sub_1");
        Assert.Equal(GatewayPaymentOutcome.Duplicate, AutoBillingRules.Apply(s, payments, inCash, Now));
        Assert.Single(payments);
    }

    [Fact]
    public void Recebido_em_dinheiro_no_Asaas_vira_pagamento_em_dinheiro_e_desfazer_estorna()
    {
        var s = Store();
        var payments = new List<PlatformPaymentDto>();
        var inCash = new GatewayPayment("pay_9", "RECEIVED_IN_CASH", 100, "sub_1");
        Assert.Equal(GatewayPaymentOutcome.Paid, AutoBillingRules.Apply(s, payments, inCash, Now));
        Assert.Equal("dinheiro", payments[0].Method);
        Assert.Equal("asaas", payments[0].Source);

        var undone = inCash with { Status = AutoBillingRules.UndoneStatus };
        Assert.Equal(GatewayPaymentOutcome.Reversed, AutoBillingRules.Apply(s, payments, undone, Now));
        Assert.Equal("Recebimento desfeito no Asaas", payments[0].ReversalReason);
    }

    [Fact]
    public async Task Recebido_em_dinheiro_e_desfazer_chamam_o_Asaas()
    {
        var handler = new Handler((_, _) => (HttpStatusCode.OK, """{"id":"pay_1","status":"RECEIVED_IN_CASH"}"""));
        var gateway = new AsaasGateway(new HttpClient(handler), Options);
        await gateway.ReceiveInCashAsync("pay_1", new DateOnly(2026, 12, 1), 100m, default);
        await gateway.UndoReceivedInCashAsync("pay_1", default);

        Assert.Equal("https://api-sandbox.asaas.com/v3/payments/pay_1/receiveInCash", handler.Calls[0].Url);
        using var json = JsonDocument.Parse(handler.Calls[0].Body!);
        Assert.Equal("2026-12-01", json.RootElement.GetProperty("paymentDate").GetString());
        Assert.Equal(100m, json.RootElement.GetProperty("value").GetDecimal());
        Assert.False(json.RootElement.GetProperty("notifyCustomer").GetBoolean());
        Assert.Equal(HttpMethod.Post, handler.Calls[1].Method);
        Assert.Equal("https://api-sandbox.asaas.com/v3/payments/pay_1/undoReceivedInCash", handler.Calls[1].Url);
    }

    [Theory]
    [InlineData("12.ABC.345/01DE-35", "12ABC34501DE35")]
    [InlineData("12abc34501de35", "12ABC34501DE35")]
    [InlineData("11.222.333/0001-81", "11222333000181")]
    [InlineData("529.982.247-25", "52998224725")]
    public void Aceita_CNPJ_alfanumerico_CNPJ_numerico_e_CPF(string input, string expected)
    {
        Assert.True(AutoBillingRules.HasValidDocument(input));
        Assert.Equal(expected, AutoBillingRules.NormalizeDocument(input));
    }

    [Theory]
    [InlineData("12.ABC.345/01DE-36")]
    [InlineData("11.111.111/1111-11")]
    [InlineData("111.111.111-11")]
    [InlineData("ABC")]
    [InlineData("")]
    public void Recusa_documento_invalido(string input) => Assert.False(AutoBillingRules.HasValidDocument(input));

    [Fact]
    public void Documento_mascarado_para_o_lojista()
    {
        Assert.Equal("•••.982.247-••", AutoBillingService.MaskDocument("52998224725"));
        Assert.Equal("11.222.333/••••-81", AutoBillingService.MaskDocument("11222333000181"));
        Assert.Equal("12.ABC.345/••••-35", AutoBillingService.MaskDocument("12ABC34501DE35"));
        Assert.Null(AutoBillingService.MaskDocument(""));
    }

    [Fact]
    public void Celular_no_formato_do_Asaas() =>
        Assert.Equal("11912345678", AutoBillingService.MobilePhone("5511912345678"));

    // ── Cliente HTTP ──

    private sealed class Handler(Func<HttpRequestMessage, string?, (HttpStatusCode, string)> reply) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Body, string? Key)> Calls { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request.Method, request.RequestUri!.ToString(), body, request.Headers.TryGetValues("access_token", out var k) ? k.First() : null));
            var (status, text) = reply(request, body);
            return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    private static PaymentsOptions Options => new(true, "chave-teste", PaymentsOptions.SandboxUrl, "token-webhook");

    [Fact]
    public async Task Cria_assinatura_com_fatura_aberta_para_o_lojista_escolher()
    {
        var handler = new Handler((_, _) => (HttpStatusCode.OK, """{"id":"sub_9","status":"ACTIVE"}"""));
        var gateway = new AsaasGateway(new HttpClient(handler), Options);
        var id = await gateway.CreateSubscriptionAsync(new GatewaySubscriptionRequest("cus_1", 810m, new DateOnly(2026, 12, 15), "SEMIANNUALLY", "WaDelivery", "ref-1"), default);

        Assert.Equal("sub_9", id);
        var call = Assert.Single(handler.Calls);
        Assert.Equal(HttpMethod.Post, call.Method);
        Assert.Equal("https://api-sandbox.asaas.com/v3/subscriptions", call.Url);
        Assert.Equal("chave-teste", call.Key);
        using var json = JsonDocument.Parse(call.Body!);
        Assert.Equal("UNDEFINED", json.RootElement.GetProperty("billingType").GetString());
        Assert.Equal(810m, json.RootElement.GetProperty("value").GetDecimal());
        Assert.Equal("2026-12-15", json.RootElement.GetProperty("nextDueDate").GetString());
        Assert.Equal("SEMIANNUALLY", json.RootElement.GetProperty("cycle").GetString());
    }

    [Fact]
    public async Task Erro_do_Asaas_vira_mensagem_legivel()
    {
        var handler = new Handler((_, _) => (HttpStatusCode.BadRequest, """{"errors":[{"code":"invalid_cpfCnpj","description":"O CPF/CNPJ informado é inválido."}]}"""));
        var gateway = new AsaasGateway(new HttpClient(handler), Options);
        var ex = await Assert.ThrowsAsync<PaymentGatewayException>(() =>
            gateway.CreateCustomerAsync(new GatewayCustomer("Loja", "123", null, null, "ref"), default));
        Assert.Contains("CPF/CNPJ informado é inválido", ex.Message);
    }

    [Fact]
    public void Webhook_le_a_cobranca_e_ignora_campos_novos()
    {
        using var doc = JsonDocument.Parse("""
            {"id":"evt_1","event":"PAYMENT_RECEIVED","payment":{"object":"payment","id":"pay_7","subscription":"sub_1",
             "customer":"cus_1","value":150.0,"status":"RECEIVED","billingType":"BOLETO","dueDate":"2026-12-15",
             "paymentDate":"2026-12-14","invoiceUrl":"https://www.asaas.com/i/7","campoNovo":{"x":1}}}
            """);
        var p = AsaasGateway.ParsePayment(doc.RootElement.GetProperty("payment"))!;
        Assert.Equal("pay_7", p.Id);
        Assert.Equal("RECEIVED", p.Status);
        Assert.Equal(150m, p.Value);
        Assert.Equal("sub_1", p.Subscription);
        Assert.Equal(new DateOnly(2026, 12, 14), p.PaymentDate);
        Assert.Equal("boleto", AutoBillingRules.MethodFor(p.BillingType));
    }
}
