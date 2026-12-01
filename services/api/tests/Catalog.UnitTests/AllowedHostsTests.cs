using Catalog.Api.Configuration;

namespace Catalog.UnitTests;

public class AllowedHostsTests
{
    private static AllowedHostsOptions Options(string raw) => new() { Hosts = AllowedHostsOptions.Parse(raw) };

    [Theory]
    [InlineData("localhost", true)]
    [InlineData("LOCALHOST:5000", true)]
    [InlineData("[::1]:8080", true)]
    [InlineData("api.exemplo.com", true)]
    [InlineData("a.api.exemplo.com", true)]
    [InlineData("exemplo.com", false)]
    [InlineData("evil.test", false)]
    [InlineData("localhost.evil.test", false)]
    [InlineData("", false)]
    public void Aceita_somente_hosts_listados(string host, bool expected)
    {
        Assert.Equal(expected, Options("localhost;[::1];*.api.exemplo.com;api.exemplo.com").IsAllowed(host));
    }
}
