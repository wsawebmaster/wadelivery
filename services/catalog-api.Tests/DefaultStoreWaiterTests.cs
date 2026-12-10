using Catalog.Api.Data;
using Catalog.Api.Models;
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

    private static AdminUserEntity Waiter(string username = "garcom-pizza", string password = "123456", string? pin = "1234", string role = "Garçom") => new()
    {
        StoreId = 9,
        Username = username,
        Role = role,
        PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, 4),
        PinHash = pin is null ? null : BCrypt.Net.BCrypt.HashPassword(pin, 4),
    };

    [Fact]
    public void HardenKnownCredentials_replaces_the_known_password_and_clears_the_known_pin()
    {
        var user = Waiter();

        Assert.True(DefaultStoreWaiter.HardenKnownCredentials(user));

        Assert.False(DefaultStoreWaiter.Matches("123456", user.PasswordHash));
        Assert.Null(user.PinHash);
        Assert.True(user.MustChangePassword);
        // Idempotente: na segunda passada não há mais nada conhecido.
        Assert.False(DefaultStoreWaiter.HardenKnownCredentials(user));
    }

    [Fact]
    public void HardenKnownCredentials_keeps_password_and_pin_chosen_by_the_store()
    {
        var user = Waiter(password: "minha-senha-forte", pin: "8642");
        var hash = user.PasswordHash;
        var pin = user.PinHash;

        Assert.False(DefaultStoreWaiter.HardenKnownCredentials(user));

        Assert.Equal(hash, user.PasswordHash);
        Assert.Equal(pin, user.PinHash);
        Assert.False(user.MustChangePassword);
    }

    [Fact]
    public void HardenKnownCredentials_clears_only_the_pin_when_the_password_was_changed()
    {
        var user = Waiter(password: "outra-senha", pin: "1234");
        var hash = user.PasswordHash;

        Assert.True(DefaultStoreWaiter.HardenKnownCredentials(user));

        Assert.Equal(hash, user.PasswordHash);
        Assert.Null(user.PinHash);
        Assert.False(user.MustChangePassword);
    }

    [Theory]
    [InlineData("garcom01", "Garçom")]      // garçom criado pelo lojista (não é o padrão)
    [InlineData("garcom-pizza", "Atendimento")]
    public void HardenKnownCredentials_ignores_accounts_that_are_not_the_default_waiter(string username, string role)
    {
        var user = Waiter(username: username, role: role);

        Assert.False(DefaultStoreWaiter.HardenKnownCredentials(user));
        Assert.True(DefaultStoreWaiter.Matches("123456", user.PasswordHash));
    }

    [Fact]
    public void Matches_treats_empty_or_invalid_hashes_as_no_match()
    {
        Assert.False(DefaultStoreWaiter.Matches("1234", null));
        Assert.False(DefaultStoreWaiter.Matches("1234", ""));
        Assert.False(DefaultStoreWaiter.Matches("1234", "não-é-bcrypt"));
    }

    [Fact]
    public void RandomSecret_is_long_and_different_each_time()
    {
        var a = DefaultStoreWaiter.RandomSecret();
        var b = DefaultStoreWaiter.RandomSecret();

        Assert.True(a.Length >= 40);
        Assert.NotEqual(a, b);
    }
}
