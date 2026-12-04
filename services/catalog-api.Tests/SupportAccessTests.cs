using System.IdentityModel.Tokens.Jwt;
using Catalog.Api.Platform.Stores;
using Catalog.Api.Services;
using Microsoft.Extensions.Configuration;

namespace Catalog.Api.Tests;

/// <summary>Acesso de suporte do Dev ao painel da loja: código de uso único e sessão de AdminLoja.</summary>
public class SupportAccessTests
{
    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private static (SupportAccessCodes Codes, ManualClock Clock) Build()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));
        return (new SupportAccessCodes(clock), clock);
    }

    [Fact]
    public void Code_is_random_url_safe_and_only_its_hash_is_comparable()
    {
        var (codes, _) = Build();
        var a = codes.Issue(7, "wagner");
        var b = codes.Issue(7, "wagner");

        Assert.NotEqual(a, b);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", a);
        Assert.Matches("^[0-9a-f]{64}$", SupportAccessCodes.Hash(a));
    }

    [Fact]
    public void Code_works_once()
    {
        var (codes, _) = Build();
        var code = codes.Issue(7, "wagner");

        var first = codes.Consume(code);
        Assert.NotNull(first);
        Assert.Equal(7, first!.StoreId);
        Assert.Equal("wagner", first.Actor);
        Assert.Null(codes.Consume(code));
    }

    [Fact]
    public void Code_expires_after_sixty_seconds()
    {
        var (codes, clock) = Build();
        var code = codes.Issue(7, "wagner");
        clock.Advance(TimeSpan.FromSeconds(61));

        Assert.Null(codes.Consume(code));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("codigo-inexistente")]
    public void Unknown_or_empty_code_is_refused(string? code)
    {
        var (codes, _) = Build();
        codes.Issue(7, "wagner");
        Assert.Null(codes.Consume(code));
    }

    [Fact]
    public void Support_session_is_store_admin_never_dev_and_short()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = "uma-chave-de-teste-bem-longa-para-hs256-0123456789",
        }).Build();
        var auth = new AuthService(config, null!);   // IssueSupportSession não usa o provedor de serviços

        var session = auth.IssueSupportSession(7, "wagner");
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(session.Token);

        Assert.Equal("AdminLoja", session.Role);
        Assert.Equal(7, session.StoreId);
        Assert.False(session.MustChangePassword);
        Assert.Equal("suporte-wagner", session.Username);
        Assert.Equal("7", jwt.Claims.First(c => c.Type == "store_id").Value);
        Assert.Equal("1", jwt.Claims.First(c => c.Type == "support").Value);
        Assert.DoesNotContain(jwt.Claims, c => c.Type == "role" && c.Value == "Dev");
        Assert.InRange((session.ExpiresAt - DateTime.UtcNow).TotalMinutes, AuthService.SupportSessionMinutes - 1, AuthService.SupportSessionMinutes);
    }
}
