using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Dockhaven.Services;

/// <summary>
/// The one check for a link that came out of an AI answer before it is opened or previewed: https only, and never this PC or
/// the local network, neither by name nor by any address the name points to. Open what comes back, not the text it came from.
/// It judges one address: whoever fetches a page must not follow redirects without asking again.
/// </summary>
internal static class LinkGuard
{
    private static readonly string[] LocalNames = ["localhost", "local", "internal", "lan", "home", "home.arpa"];

    /// <summary>The address that may be opened, or null. Nothing is looked up for a link that is refused by its text alone.</summary>
    internal static async Task<Uri?> AllowedAsync(string? link, CancellationToken token,
        Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null, IReadOnlyList<(IPAddress Address, int Prefix)>? here = null)
    {
        if (string.IsNullOrWhiteSpace(link) || link.Length > 2000 || link.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))) return null;
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0) return null;
        try
        {
            IPAddress[] addresses;
            if (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6) addresses = [IPAddress.Parse(uri.IdnHost)];
            else
            {
                var name = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
                // A name without a dot is a machine of the local network (or localhost).
                if (!name.Contains('.') || LocalNames.Any(local => name.EndsWith("." + local, StringComparison.Ordinal))) return null;
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(TimeSpan.FromSeconds(5));
                addresses = await (resolve ?? Dns.GetHostAddressesAsync)(name, limit.Token);
            }
            here ??= Here();
            return addresses.Length > 0 && addresses.All(a => IsPublic(a) && !IsNear(a, here)) ? uri : null;
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException or FormatException or OperationCanceledException or UriFormatException) { return null; }
    }

    private static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
            return b[0] switch
            {
                0 or 10 or 127 or >= 224 => false,       // "this network", private, this PC, multicast and reserved
                100 => b[1] is < 64 or > 127,            // carrier-grade NAT
                169 => b[1] != 254,                      // link local
                172 => b[1] is < 16 or > 31,
                192 => b[1] != 168 && !(b[1] == 0 && b[2] is 0 or 2),
                198 => b[1] is not (18 or 19) && !(b[1] == 51 && b[2] == 100),
                203 => !(b[1] == 0 && b[2] == 113),
                _ => true
            };
        // NAT64 and 6to4 carry an IPv4 address: that one decides.
        if (b.AsSpan(0, 12).SequenceEqual((ReadOnlySpan<byte>)[0, 0x64, 0xff, 0x9b, 0, 0, 0, 0, 0, 0, 0, 0])) return IsPublic(new IPAddress(b.AsSpan(12, 4)));
        if (b[0] == 0x20 && b[1] == 0x02) return IsPublic(new IPAddress(b.AsSpan(2, 4)));
        // Otherwise only global unicast (2000::/3), without Teredo and the documentation range.
        return (b[0] & 0xE0) == 0x20 && !(b[0] == 0x20 && b[1] == 0x01 && (b[2], b[3]) is (0, 0) or (0x0d, 0xb8));
    }

    /// <summary>This PC's own address or one on its subnet: a router or another computer can have a public address too.</summary>
    private static bool IsNear(IPAddress address, IReadOnlyList<(IPAddress Address, int Prefix)> here)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var bytes = address.GetAddressBytes();
        return here.Any(mine =>
        {
            if (mine.Address.AddressFamily != address.AddressFamily) return false;
            var own = mine.Address.GetAddressBytes();
            // A prefix too wide to be a real subnet (a VPN may report 0) counts as the one address.
            var bits = mine.Prefix < (bytes.Length == 4 ? 8 : 48) ? bytes.Length * 8 : Math.Min(mine.Prefix, bytes.Length * 8);
            for (var i = 0; i < bits; i++)
                if (((bytes[i / 8] ^ own[i / 8]) & (0x80 >> (i % 8))) != 0) return false;
            return true;
        });
    }

    private static List<(IPAddress, int)> Here()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => (a.Address, a.PrefixLength)).ToList();
        }
        catch (NetworkInformationException) { return []; }
    }
}
