using Catalog.Api;
using Catalog.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Catalog.Api.Tests;

/// <summary>E-mail "Confirmar e criar senha" do cadastro: conteúdo, token e configuração.</summary>
public class EmailConfirmationTests
{
    [Fact]
    public void Message_has_the_link_and_never_a_password()
    {
        var link = "https://wadelivery.com.br/confirmar-email?token=abc_DEF-123";
        var msg = EmailConfirmationService.BuildMessage("dono@loja.com.br", "Burger <Top>", link, 48);

        Assert.Equal("dono@loja.com.br", msg.To);
        Assert.Contains("Burger <Top>", msg.Subject);
        Assert.Contains(link, msg.Text);
        Assert.Contains("Confirmar e criar senha", msg.Html);
        Assert.Contains("Burger &lt;Top&gt;", msg.Html);      // nome da loja escapado no HTML
        Assert.DoesNotContain("Burger <Top>", msg.Html);
        Assert.Contains("48 horas", msg.Text);
        Assert.DoesNotContain("senha temporária", msg.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("joao.silva@gmail.com", "jo•••@gmail.com")]
    [InlineData("a@b.com", "a•••@b.com")]
    [InlineData("sem-arroba", "")]
    [InlineData(null, "")]
    public void Link_page_shows_only_a_masked_address(string? email, string expected) =>
        Assert.Equal(expected, EmailConfirmationService.MaskEmail(email));

    [Fact]
    public void Only_the_sha256_of_the_token_is_stored()
    {
        var hash = EmailConfirmationService.Hash("token-de-teste");
        Assert.Equal(64, hash.Length);
        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.Equal(hash, EmailConfirmationService.Hash("token-de-teste"));
        Assert.NotEqual(hash, EmailConfirmationService.Hash("token-de-teste2"));
    }

    [Theory]
    [InlineData("12345", false)]
    [InlineData("123456", true)]
    [InlineData(null, false)]
    public void New_password_follows_the_change_password_rules(string? password, bool valid) =>
        Assert.Equal(valid, CatalogInputValidation.ValidateNewPassword(password) is null);

    [Fact]
    public void Confirmation_page_path_is_a_reserved_slug() =>
        Assert.False(CatalogInputValidation.IsValidTenantSlug("confirmar-email"));

    [Theory]
    [InlineData("termos")]
    [InlineData("privacidade")]
    public void Legal_page_paths_are_reserved_slugs(string slug) =>
        Assert.False(CatalogInputValidation.IsValidTenantSlug(slug));

    [Fact]
    public void Smtp_sender_is_off_by_default_and_needs_host_and_sender()
    {
        IEmailSender Sender(Dictionary<string, string?> values) =>
            new SmtpEmailSender(new ConfigurationBuilder().AddInMemoryCollection(values).Build(), NullLogger<SmtpEmailSender>.Instance);

        Assert.False(Sender(new()).IsEnabled);
        Assert.False(Sender(new() { ["Email:Enabled"] = "true", ["Email:From"] = "no-reply@x.com" }).IsEnabled);
        Assert.False(Sender(new() { ["Email:Enabled"] = "false", ["Email:From"] = "no-reply@x.com", ["Email:Smtp:Host"] = "smtp.x.com" }).IsEnabled);
        Assert.True(Sender(new() { ["Email:Enabled"] = "true", ["Email:From"] = "no-reply@x.com", ["Email:Smtp:Host"] = "smtp.x.com" }).IsEnabled);

        // Configurado (servidor + remetente) independe de Email:Enabled; é o que o aviso interno exige.
        Assert.True(Sender(new() { ["Email:From"] = "no-reply@x.com", ["Email:Smtp:Host"] = "smtp.x.com" }).IsConfigured);
        Assert.False(Sender(new() { ["Email:Enabled"] = "true", ["Email:From"] = "no-reply@x.com" }).IsConfigured);
    }

    [Fact]
    public async Task Disabled_sender_does_not_send()
    {
        var sender = new SmtpEmailSender(new ConfigurationBuilder().Build(), NullLogger<SmtpEmailSender>.Instance);
        Assert.False(await sender.SendAsync(new EmailMessage("a@b.com", "s", "<p>h</p>", "t")));
        // Sem SMTP, nem o aviso interno sai.
        Assert.False(await sender.SendAsync(new EmailMessage("a@b.com", "s", "<p>h</p>", "t"), internalNotice: true));
    }
}
