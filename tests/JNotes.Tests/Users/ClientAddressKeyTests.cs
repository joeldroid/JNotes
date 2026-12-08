using System.Net;
using JNotes.Core.Users;

namespace JNotes.Tests.Users;

public class ClientAddressKeyTests
{
    [Theory]
    [InlineData("127.0.0.1")] // loopback
    [InlineData("127.4.5.6")]
    [InlineData("::1")]
    [InlineData("10.0.0.1")] // RFC 1918
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.20")]
    [InlineData("100.64.0.1")] // carrier-grade NAT
    [InlineData("100.127.255.255")]
    [InlineData("169.254.10.10")] // link-local
    [InlineData("fe80::1")]
    [InlineData("febf::1")]
    [InlineData("fc00::1")] // unique local
    [InlineData("fd12:3456:789a::1")]
    [InlineData("::ffff:127.0.0.1")] // IPv4-mapped IPv6 is judged as the IPv4 address
    [InlineData("::ffff:192.168.1.20")]
    public void A_private_address_has_no_key(string address) =>
        Assert.Null(ClientAddressKey.For(IPAddress.Parse(address)));

    [Fact]
    public void No_address_has_no_key() => Assert.Null(ClientAddressKey.For(null));

    [Theory]
    [InlineData("203.0.113.7")]
    [InlineData("8.8.8.8")]
    [InlineData("172.15.255.255")] // either side of the private ranges
    [InlineData("172.32.0.1")]
    [InlineData("100.63.255.255")]
    [InlineData("100.128.0.1")]
    public void A_public_IPv4_address_is_its_own_key(string address) =>
        Assert.Equal(address, ClientAddressKey.For(IPAddress.Parse(address)));

    [Fact]
    public void A_mapped_public_address_has_the_IPv4_addresss_key() =>
        Assert.Equal("203.0.113.7", ClientAddressKey.For(IPAddress.Parse("::ffff:203.0.113.7")));

    [Fact]
    public void IPv6_addresses_are_counted_by_their_slash_64()
    {
        var first = ClientAddressKey.For(IPAddress.Parse("2001:db8:1:2::1"));

        Assert.Equal("2001:db8:1:2::/64", first);
        Assert.Equal(first, ClientAddressKey.For(IPAddress.Parse("2001:db8:1:2:ffff:eeee:dddd:cccc")));
        Assert.NotEqual(first, ClientAddressKey.For(IPAddress.Parse("2001:db8:1:3::1")));
    }
}
