using Orders.Api;
using Orders.Api.Data;
using Orders.Api.Models;

namespace Orders.Api.Tests;

public class CustomerOrderSearchTests
{
    private static OrderEntity Order(string id, string name, string phone, string fulfillment = "delivery", string status = OrderStatus.Delivered) =>
        new() { OrderId = id, CustomerName = name, CustomerPhone = phone, FulfillmentType = fulfillment, Status = status };

    private static readonly OrderEntity[] Orders =
    [
        Order("A", "Maria Souza", "11912345678"),
        Order("B", "João Pedro", "11991112222", "pickup"),
        Order("C", "Cliente", "", "dine_in"),
        Order("D", "Maria Lima", "21988887777", status: OrderStatus.Cancelled),
        Order("E", "MARIANA", "11912340000"),
        Order("F", "Mariazinha", "", "dine_in"),
        Order("G", " cliente ", "11912349999", "dine_in")
    ];

    private static string[] Search(string q) =>
        CustomerOrderSearch.Apply(Orders.AsQueryable(), CustomerOrderSearch.Parse(q)!).Select(o => o.OrderId).ToArray();

    [Theory]
    [InlineData("(11) 91234-5678", "11912345678")]
    [InlineData("5678", "5678")]
    public void Parse_digits_only_term_searches_phone(string q, string digits)
    {
        var c = CustomerOrderSearch.Parse(q);
        Assert.Equal(digits, c?.PhoneDigits);
        Assert.Null(c?.NameLower);
    }

    [Theory]
    [InlineData("")]
    [InlineData("123")]
    [InlineData("a")]
    public void Parse_rejects_short_terms(string q) => Assert.Null(CustomerOrderSearch.Parse(q));

    [Fact]
    public void Phone_search_matches_partial_digits()
    {
        Assert.Equal(["A", "E"], Search("91234"));
        Assert.Equal(["B"], Search("(11) 99111-2222"));
    }

    [Fact]
    public void Name_search_is_case_insensitive_includes_named_dine_in_and_skips_cancelled()
    {
        Assert.Equal(["A", "E", "F"], Search("maria"));
        Assert.Empty(Search("cliente"));
    }

    [Fact]
    public void Dine_in_with_generic_name_is_skipped_even_by_phone()
    {
        Assert.Equal(["A", "E"], Search("91234"));
        Assert.Empty(Search("9999"));
    }

    [Theory]
    [InlineData(null, CustomerOrderSearch.DefaultLimit)]
    [InlineData(0, 1)]
    [InlineData(500, CustomerOrderSearch.MaxLimit)]
    public void Limit_is_clamped(int? limit, int expected) => Assert.Equal(expected, CustomerOrderSearch.ClampLimit(limit));
}

public class ServiceModeTests
{
    [Theory]
    [InlineData("balcao", null, "eat_in")]
    [InlineData("balcao", "takeaway", "takeaway")]
    [InlineData("balcao", "TAKEAWAY", "takeaway")]
    [InlineData("balcao", "qualquer", "eat_in")]
    [InlineData("telefone", "takeaway", null)]
    [InlineData(null, "eat_in", null)]
    public void Only_balcao_keeps_service_mode_defaulting_to_eat_in(string? source, string? mode, string? expected) =>
        Assert.Equal(expected, OrderValidation.NormalizeServiceMode(source, mode));
}
