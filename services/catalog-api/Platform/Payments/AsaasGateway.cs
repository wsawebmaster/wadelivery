using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Catalog.Api.Platform.Payments;

/// <summary>
/// Cobrança automática das mensalidades (Payments:*). Desligada por padrão: sem Enabled=true e sem a chave
/// do Asaas tudo segue no registro manual. A chave vem só de variável de ambiente (PAYMENTS_ASAAS_API_KEY).
/// </summary>
public sealed record PaymentsOptions(bool Enabled, string? ApiKey, string BaseUrl, string? WebhookToken)
{
    public const string SandboxUrl = "https://api-sandbox.asaas.com/v3";

    public bool IsActive => Enabled && !string.IsNullOrWhiteSpace(ApiKey);
    public bool IsSandbox => BaseUrl.Contains("sandbox", StringComparison.OrdinalIgnoreCase);

    public static PaymentsOptions FromConfig(IConfiguration config) => new(
        config.GetValue("Payments:Enabled", false),
        config["Payments:Asaas:ApiKey"],
        string.IsNullOrWhiteSpace(config["Payments:Asaas:BaseUrl"]) ? SandboxUrl : config["Payments:Asaas:BaseUrl"]!.TrimEnd('/'),
        config["Payments:Asaas:WebhookToken"]);
}

public sealed record GatewayCustomer(string Name, string CpfCnpj, string? Email, string? MobilePhone, string ExternalReference);

/// <param name="Cycle">MONTHLY | QUARTERLY | SEMIANNUALLY | YEARLY.</param>
public sealed record GatewaySubscriptionRequest(
    string CustomerId, decimal Value, DateOnly NextDueDate, string Cycle, string Description, string ExternalReference);

/// <summary>Cobrança (payment) do Asaas, só com o que o sistema usa.</summary>
public sealed record GatewayPayment(
    string Id,
    string Status,
    decimal Value,
    string? Subscription = null,
    string? Customer = null,
    DateOnly? DueDate = null,
    DateOnly? PaymentDate = null,
    string? BillingType = null,
    string? InvoiceUrl = null,
    string? ExternalReference = null,
    /// <summary>Comprovante do pagamento (quando pago).</summary>
    string? ReceiptUrl = null);

public sealed class PaymentGatewayException(string message) : Exception(message);

public interface IPaymentGateway
{
    Task<string?> FindCustomerAsync(string externalReference, CancellationToken ct);
    Task<string> CreateCustomerAsync(GatewayCustomer customer, CancellationToken ct);
    Task<string> CreateSubscriptionAsync(GatewaySubscriptionRequest request, CancellationToken ct);
    Task UpdateSubscriptionAsync(string subscriptionId, decimal value, string cycle, CancellationToken ct);
    Task CancelSubscriptionAsync(string subscriptionId, CancellationToken ct);
    Task<IReadOnlyList<GatewayPayment>> ListSubscriptionPaymentsAsync(string subscriptionId, CancellationToken ct);
    /// <summary>"Confirmar recebimento em dinheiro": a cobrança vira RECEIVED_IN_CASH (nenhum dinheiro passa pelo Asaas).</summary>
    Task ReceiveInCashAsync(string paymentId, DateOnly paymentDate, decimal value, CancellationToken ct);
    /// <summary>Desfaz o "recebido em dinheiro": a cobrança volta a ficar em aberto.</summary>
    Task UndoReceivedInCashAsync(string paymentId, CancellationToken ct);
}

/// <summary>Cliente REST do Asaas v3 (header access_token; sem SDK).</summary>
public sealed class AsaasGateway(HttpClient http, PaymentsOptions options) : IPaymentGateway
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public async Task<string?> FindCustomerAsync(string externalReference, CancellationToken ct)
    {
        using var doc = await SendAsync(HttpMethod.Get, $"customers?externalReference={Uri.EscapeDataString(externalReference)}&limit=1", null, ct);
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            foreach (var item in data.EnumerateArray())
                if (Str(item, "id") is { } id && !Bool(item, "deleted")) return id;
        return null;
    }

    public async Task<string> CreateCustomerAsync(GatewayCustomer c, CancellationToken ct)
    {
        using var doc = await SendAsync(HttpMethod.Post, "customers", new
        {
            name = c.Name,
            cpfCnpj = c.CpfCnpj,
            email = c.Email,
            mobilePhone = c.MobilePhone,
            externalReference = c.ExternalReference,
        }, ct);
        return Str(doc.RootElement, "id") ?? throw new PaymentGatewayException("O Asaas não devolveu o id do cliente.");
    }

    public async Task<string> CreateSubscriptionAsync(GatewaySubscriptionRequest r, CancellationToken ct)
    {
        using var doc = await SendAsync(HttpMethod.Post, "subscriptions", new
        {
            customer = r.CustomerId,
            // UNDEFINED: a fatura deixa o lojista escolher Pix, boleto ou cartão.
            billingType = "UNDEFINED",
            value = r.Value,
            nextDueDate = r.NextDueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            cycle = r.Cycle,
            description = r.Description,
            externalReference = r.ExternalReference,
        }, ct);
        return Str(doc.RootElement, "id") ?? throw new PaymentGatewayException("O Asaas não devolveu o id da assinatura.");
    }

    public async Task UpdateSubscriptionAsync(string subscriptionId, decimal value, string cycle, CancellationToken ct)
    {
        using var _ = await SendAsync(HttpMethod.Put, $"subscriptions/{Uri.EscapeDataString(subscriptionId)}",
            new { value, cycle, updatePendingPayments = true }, ct);
    }

    public async Task CancelSubscriptionAsync(string subscriptionId, CancellationToken ct)
    {
        using var _ = await SendAsync(HttpMethod.Delete, $"subscriptions/{Uri.EscapeDataString(subscriptionId)}", null, ct);
    }

    public async Task<IReadOnlyList<GatewayPayment>> ListSubscriptionPaymentsAsync(string subscriptionId, CancellationToken ct)
    {
        using var doc = await SendAsync(HttpMethod.Get, $"subscriptions/{Uri.EscapeDataString(subscriptionId)}/payments?limit=100", null, ct);
        var list = new List<GatewayPayment>();
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            foreach (var item in data.EnumerateArray())
                if (ParsePayment(item) is { } p) list.Add(p);
        return list;
    }

    public async Task ReceiveInCashAsync(string paymentId, DateOnly paymentDate, decimal value, CancellationToken ct)
    {
        using var _ = await SendAsync(HttpMethod.Post, $"payments/{Uri.EscapeDataString(paymentId)}/receiveInCash", new
        {
            paymentDate = paymentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            value,
            notifyCustomer = false,
        }, ct);
    }

    public async Task UndoReceivedInCashAsync(string paymentId, CancellationToken ct)
    {
        using var _ = await SendAsync(HttpMethod.Post, $"payments/{Uri.EscapeDataString(paymentId)}/undoReceivedInCash", new { }, ct);
    }

    /// <summary>Lê uma cobrança do JSON do Asaas (webhook ou listagem); campos desconhecidos são ignorados.</summary>
    public static GatewayPayment? ParsePayment(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || Str(e, "id") is not { } id) return null;
        if (Bool(e, "deleted")) return null;
        decimal value = 0;
        if (e.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number) value = v.GetDecimal();
        return new GatewayPayment(
            id,
            (Str(e, "status") ?? "").ToUpperInvariant(),
            value,
            Str(e, "subscription"),
            Str(e, "customer"),
            Date(e, "dueDate"),
            Date(e, "paymentDate") ?? Date(e, "clientPaymentDate") ?? Date(e, "confirmedDate"),
            Str(e, "billingType"),
            Str(e, "invoiceUrl"),
            Str(e, "externalReference"),
            Str(e, "transactionReceiptUrl"));
    }

    private async Task<JsonDocument> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, $"{options.BaseUrl}/{path}");
        request.Headers.Add("access_token", options.ApiKey);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("WaDelivery", "1.0"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new PaymentGatewayException(ErrorText(text, (int)response.StatusCode));
        return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
    }

    /// <summary>Mensagem do Asaas ({"errors":[{"description":...}]}) sem repetir a resposta inteira.</summary>
    public static string ErrorText(string body, int status)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
            {
                var parts = errors.EnumerateArray().Select(x => Str(x, "description")).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
                if (parts.Count > 0) return $"Asaas ({status}): {string.Join(" ", parts)}";
            }
        }
        catch (JsonException) { }
        return status == 401 ? "Asaas (401): chave da API inválida." : $"Asaas respondeu {status}.";
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static DateOnly? Date(JsonElement e, string name) =>
        Str(e, name) is { } s && DateOnly.TryParse(s.Length >= 10 ? s[..10] : s, CultureInfo.InvariantCulture, out var d) ? d : null;
}
