using Catalog.Api;

namespace Catalog.Api.Tests;

public class CorsLanTests
{
    private static readonly string[] Configured =
    [
        "http://localhost:8081",
        "https://wadelivery.com.br",
        "https://www.wadelivery.com.br",
        "https://*.wadelivery.com.br"
    ];

    [Theory]
    [InlineData("http://localhost:8081")]
    [InlineData("https://wadelivery.com.br")]
    [InlineData("https://www.wadelivery.com.br")]
    public void Exact_configured_origins_are_allowed(string origin)
    {
        Assert.True(CorsLan.IsOriginAllowed(origin, Configured));
    }

    [Theory]
    [InlineData("https://fabin.wadelivery.com.br")]
    [InlineData("https://gota.acai.wadelivery.com.br")]
    public void Wildcard_matches_subdomains(string origin)
    {
        Assert.True(CorsLan.IsOriginAllowed(origin, Configured));
    }

    [Theory]
    [InlineData("https://outrodominio.com")]
    [InlineData("http://wadelivery.com.br")]
    [InlineData("https://wadelivery.com.br.evil.com")]
    public void Unconfigured_public_origins_are_rejected(string origin)
    {
        Assert.False(CorsLan.IsOriginAllowed(origin, Configured));
    }

    [Fact]
    public void Wildcard_does_not_match_bare_domain()
    {
        Assert.False(CorsLan.IsOriginAllowed("https://wadelivery.com.br", ["https://*.wadelivery.com.br"]));
    }

    [Fact]
    public void Wildcard_respects_scheme()
    {
        Assert.False(CorsLan.IsOriginAllowed("http://fabin.wadelivery.com.br", ["https://*.wadelivery.com.br"]));
    }

    [Fact]
    public void Wildcard_matches_when_port_matches()
    {
        Assert.True(CorsLan.IsOriginAllowed("https://fabin.wadelivery.com.br:8443", ["https://*.wadelivery.com.br:8443"]));
    }

    [Fact]
    public void Wildcard_rejects_when_port_differs()
    {
        Assert.False(CorsLan.IsOriginAllowed("https://fabin.wadelivery.com.br", ["https://*.wadelivery.com.br:8443"]));
    }

    [Theory]
    [InlineData("http://localhost:8080")]
    [InlineData("http://192.168.0.10:8080")]
    [InlineData("http://192.168.15.7:3000")] // Next.js aberto pelo IP da rede (celular)
    public void Lan_hosts_on_allowed_ports_are_allowed_in_development(string origin)
    {
        Assert.True(CorsLan.IsOriginAllowed(origin, [], allowLan: true));
    }

    [Theory]
    [InlineData("http://localhost:8080")]
    [InlineData("http://192.168.0.10:8080")]
    [InlineData("http://192.168.15.7:3000")]
    public void Lan_hosts_are_rejected_outside_development(string origin)
    {
        Assert.False(CorsLan.IsOriginAllowed(origin, []));
        Assert.False(CorsLan.IsOriginAllowed(origin, [], allowLan: false));
    }

    [Theory]
    [InlineData("http://203.0.113.5:3000")]
    [InlineData("http://192.168.15.7:4000")]
    public void Lan_port_3000_does_not_open_public_hosts_or_other_ports(string origin)
    {
        Assert.False(CorsLan.IsOriginAllowed(origin, [], allowLan: true));
    }
}
