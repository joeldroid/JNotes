using System.Net;
using System.Net.Sockets;

namespace JNotes.Core.Users;

/// <summary>
/// The key the per-address sign-in limit counts a client under, or null when the address must not be limited. Only public
/// addresses are: behind a reverse proxy that doesn't forward the client's address every request comes from the proxy's private
/// one, so limiting it would be one global counter that a single attacker could use to lock everyone out. Pure and static, like
/// <see cref="UserValidation"/>.
/// </summary>
public static class ClientAddressKey
{
    public static string? For(IPAddress? address)
    {
        if (address is null)
        {
            return null;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return null;
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var isPrivate = bytes[0] == 10 // RFC 1918
                || (bytes[0] == 172 && (bytes[1] & 0xF0) == 16) // RFC 1918
                || (bytes[0] == 192 && bytes[1] == 168) // RFC 1918
                || (bytes[0] == 100 && (bytes[1] & 0xC0) == 64) // 100.64/10, carrier-grade NAT (and Tailscale)
                || (bytes[0] == 169 && bytes[1] == 254); // link-local
            return isPrivate ? null : address.ToString();
        }

        if ((bytes[0] & 0xFE) == 0xFC || address.IsIPv6LinkLocal) // fc00::/7 (unique local), fe80::/10
        {
            return null;
        }

        // One IPv6 subscriber normally holds a whole /64, so count the network, not the address.
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }
}
