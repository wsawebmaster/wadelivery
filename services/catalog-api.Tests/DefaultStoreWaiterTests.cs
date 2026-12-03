using Catalog.Api.Services;

namespace Catalog.Api.Tests;

public class DefaultStoreWaiterTests
{
    [Theory]
    [InlineData("fabin", 1, "garcom-fabin")]
    [InlineData("Acai-do-Vava", 19, "garcom-acai-do-vava")]
    [InlineData("bar do roxao", 36, "garcom-bar-do-roxao")]
    [InlineData("", 42, "garcom-loja42")]
    [InlineData(null, 7, "garcom-loja7")]
    public void UsernameFor_uses_the_slug_and_falls_back_to_the_store_id(string? slug, int storeId, string expected)
    {
        Assert.Equal(expected, DefaultStoreWaiter.UsernameFor(slug, storeId));
    }

    [Fact]
    public void UsernameFor_stays_within_the_64_character_limit()
    {
        var username = DefaultStoreWaiter.UsernameFor(new string('a', 120), 5);

        Assert.True(username.Length <= DefaultStoreWaiter.MaxUsernameLength);
        Assert.StartsWith(DefaultStoreWaiter.UsernamePrefix, username);
        Assert.Matches("^[a-zA-Z0-9][a-zA-Z0-9_-]*$", username);
    }

    [Fact]
    public void UsernameFor_keeps_only_letters_numbers_and_dashes()
    {
        Assert.Equal("garcom-loja-da-praca", DefaultStoreWaiter.UsernameFor("Loja da Praça!", 9));
    }

    [Theory]
    [InlineData("Garçom")]
    [InlineData("Garcom")]
    [InlineData("garcom")]
    [InlineData("GARÇOM")]
    public void IsWaiterRole_accepts_the_waiter_role_with_or_without_accent(string role)
    {
        Assert.True(DefaultStoreWaiter.IsWaiterRole(role));
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("AdminLoja")]
    [InlineData("Atendimento")]
    [InlineData("Dev")]
    [InlineData("")]
    [InlineData(null)]
    public void IsWaiterRole_rejects_other_roles(string? role)
    {
        Assert.False(DefaultStoreWaiter.IsWaiterRole(role));
    }
}
