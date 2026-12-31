using System.Management;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace Dockhaven.Services;

internal enum DoctorStep { Adapter, Router, Names, Internet, SignIn }
internal enum DoctorState { Ok, Note, Failed, Skipped }
internal enum RestartOutcome { Back, Declined, Failed, NotBack, NoAddress }

/// <summary>One result: <see cref="Key"/> is the UiText sentence, <see cref="Arg"/> what goes into it.</summary>
internal sealed record DoctorLine(DoctorStep Step, DoctorState State, string Key, string Arg = "");

internal sealed record DoctorAdapter(string Id, string Name, bool Up, bool Vpn, bool Virtual, bool Route,
    IReadOnlyList<IPAddress> Addresses, IReadOnlyList<IPAddress> Gateways);

internal sealed record PortalAnswer(int Status, string Body);

/// <param name="RestartId">The device instance id of the adapter the check used, when restarting it may help; else null.</param>
internal sealed record DoctorReport(IReadOnlyList<DoctorLine> Lines, DoctorAdapter? Adapter, bool CanFlush, string? RestartId);

/// <summary>What the check asks of the PC. Tests answer with made-up values.</summary>
internal interface IConnectionProbe
{
    Task<IReadOnlyList<DoctorAdapter>> AdaptersAsync();
    /// <summary>The proxy Windows would use for the test address, as host:port, or null.</summary>
    Task<string?> ProxyAsync();
    Task<bool> PingAsync(IPAddress address, CancellationToken cancel);
    Task<bool> ResolveAsync(string host, CancellationToken cancel);
    Task<PortalAnswer?> AskPortalAsync(CancellationToken cancel);
    Task<string?> DeviceInstanceIdAsync(string adapterId);
}

/// <summary>
/// The steps of the connection check: adapter, router, DNS, internet, sign-in page. Nothing here changes anything; the two
/// fixes are started by the window after a yes.
/// </summary>
internal static class ConnectionDoctor
{
    // The connection test Windows itself uses. The only address this feature asks.
    internal const string TestHost = "www.msftconnecttest.com";
    internal const string TestUrl = "http://" + TestHost + "/connecttest.txt";
    private const string TestBody = "Microsoft Connect Test";

    private static bool Usable(IPAddress a) => a.AddressFamily == AddressFamily.InterNetwork
        ? a.GetAddressBytes() is not [169, 254, ..] && !a.Equals(IPAddress.Any) && !IPAddress.IsLoopback(a)
        : !a.IsIPv6LinkLocal && !a.Equals(IPAddress.IPv6Any) && !IPAddress.IsLoopback(a);

    private static bool Connected(DoctorAdapter adapter) => adapter.Up && adapter.Addresses.Any(Usable);

    private static bool Ipv4(IPAddress a) => a.AddressFamily == AddressFamily.InterNetwork && Usable(a);

    /// <summary>The adapter the check is about: the one Windows sends through, else the likeliest real one that is up.</summary>
    internal static DoctorAdapter? Pick(IReadOnlyList<DoctorAdapter> adapters) => adapters.Where(a => a.Up && a.Addresses.Count > 0)
        // A virtual switch or a VPN that nothing goes through is up on a PC that is connected to nothing.
        .Where(a => a.Route || a.Gateways.Count > 0 || !(a.Virtual || a.Vpn))
        .OrderByDescending(a => a.Route)
        .ThenBy(a => a.Vpn)
        .ThenBy(a => a.Virtual)
        .ThenByDescending(a => a.Gateways.Count > 0)
        .ThenByDescending(Connected)
        .FirstOrDefault();

    internal static async Task<DoctorReport> CheckAsync(IConnectionProbe probe, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var adapters = await probe.AdaptersAsync();
        cancel.ThrowIfCancellationRequested();
        if (Pick(adapters) is not { } used)
            return new([new(DoctorStep.Adapter, DoctorState.Failed, "DoctorAdapterNone")], null, false, null);
        if (!Connected(used))
            return new([new(DoctorStep.Adapter, DoctorState.Failed, "DoctorAdapterNoAddress", used.Name)], used, false, await RestartIdAsync(probe, used));

        var lines = new List<DoctorLine> { new(DoctorStep.Adapter, DoctorState.Ok, "DoctorAdapterOk", used.Name) };
        var up = adapters.Where(a => a.Up).ToList();
        if (up.FirstOrDefault(a => a.Vpn && Connected(a)) is { } vpn) lines.Add(new(DoctorStep.Adapter, DoctorState.Note, "DoctorVpn", vpn.Name));
        if (up.Count(a => !a.Vpn && !a.Virtual && Connected(a)) > 1) lines.Add(new(DoctorStep.Adapter, DoctorState.Note, "DoctorSeveral", used.Name));
        var proxy = await probe.ProxyAsync();
        if (proxy is not null) lines.Add(new(DoctorStep.Adapter, DoctorState.Note, "DoctorProxy", proxy));

        // IPv4 first; a network with IPv6 only has an IPv6 router.
        var gateway = used.Gateways.OrderBy(g => g.AddressFamily != AddressFamily.InterNetwork).FirstOrDefault();
        var pinged = gateway is not null && await probe.PingAsync(gateway, cancel);
        cancel.ThrowIfCancellationRequested();
        var resolved = await probe.ResolveAsync(TestHost, cancel);
        cancel.ThrowIfCancellationRequested();
        // Behind a proxy the proxy looks the name up; without one a name that does not resolve cannot be asked.
        var answer = resolved || proxy is not null ? await probe.AskPortalAsync(cancel) : null;
        cancel.ThrowIfCancellationRequested();

        // The test address has no IPv6 of its own, so on a connection without IPv4 silence says nothing.
        var onlyIpv6 = answer is null && !used.Addresses.Any(Ipv4);
        var namesFailed = !resolved && answer is null;
        var untested = onlyIpv6 || namesFailed && proxy is null;

        // Any answer, a sign-in page too, shows that the way through the router works.
        lines.Add(pinged ? new(DoctorStep.Router, DoctorState.Ok, "DoctorRouterOk")
            : answer is not null ? new(DoctorStep.Router, DoctorState.Note, gateway is null ? "DoctorRouterNone" : "DoctorRouterSilent")
            : gateway is not null ? untested ? new(DoctorStep.Router, DoctorState.Note, "DoctorRouterUnsure")
                : new(DoctorStep.Router, DoctorState.Failed, "DoctorRouterDown")
            : used.Vpn ? new(DoctorStep.Router, DoctorState.Note, "DoctorRouterNone")
            : new(DoctorStep.Router, DoctorState.Failed, "DoctorRouterMissing"));

        lines.Add(resolved ? new(DoctorStep.Names, DoctorState.Ok, "DoctorNamesOk")
            : namesFailed ? new(DoctorStep.Names, DoctorState.Failed, "DoctorNamesFailed")
            : new(DoctorStep.Names, DoctorState.Note, "DoctorNamesProxy"));

        var signIn = false;
        var proxyAsks = answer?.Status == 407;
        if (answer is { Status: 200, Body: TestBody })
        {
            lines.Add(new(DoctorStep.Internet, DoctorState.Ok, "DoctorInternetOk"));
            lines.Add(new(DoctorStep.SignIn, DoctorState.Ok, "DoctorSignInNone"));
        }
        else if (answer is { Status: 200 or 511 or >= 300 and < 400 })
        {
            signIn = true;
            lines.Add(new(DoctorStep.Internet, DoctorState.Failed, "DoctorInternetBlocked"));
            lines.Add(new(DoctorStep.SignIn, DoctorState.Failed, "DoctorSignInNeeded"));
        }
        else lines.Add(proxyAsks ? new(DoctorStep.Internet, DoctorState.Failed, "DoctorInternetProxy")
            : answer is not null ? new(DoctorStep.Internet, DoctorState.Failed, "DoctorInternetError", answer.Status.ToString())
            : namesFailed && proxy is null ? new(DoctorStep.Internet, DoctorState.Skipped, "DoctorInternetUnknown")
            : onlyIpv6 ? new(DoctorStep.Internet, DoctorState.Skipped, "DoctorInternetIpv6")
            : proxy is not null ? new(DoctorStep.Internet, DoctorState.Failed, "DoctorProxySilent", proxy)
            : new(DoctorStep.Internet, DoctorState.Failed, "DoctorInternetNone"));

        // A sign-in page and a proxy's password are not cured by restarting anything.
        var restart = !signIn && !proxyAsks && !onlyIpv6 && lines.Any(l => l.State == DoctorState.Failed);
        return new(lines, used, namesFailed, restart ? await RestartIdAsync(probe, used) : null);
    }

    /// <summary>The form the elevated tool accepts, checked here before the id goes to it.</summary>
    private static bool CanRestart(string? id) => id is not null && ElevatedTool.StartInfo("pnputil.exe", ["/restart-device", id]) is not null;

    private static async Task<string?> RestartIdAsync(IConnectionProbe probe, DoctorAdapter adapter)
    {
        if (adapter.Vpn) return null; // the VPN's own program looks after its adapter
        var id = await probe.DeviceInstanceIdAsync(adapter.Id);
        return CanRestart(id) ? id : null;
    }

    /// <summary>Restarts the adapter in one command through <paramref name="tool"/>, then waits for it to have an address again.</summary>
    internal static async Task<RestartOutcome> RestartAsync(IConnectionProbe probe, string adapterId, string instanceId,
        Func<string, Task<ElevatedResult>> tool, Func<TimeSpan, CancellationToken, Task> wait, CancellationToken cancel)
    {
        if (!CanRestart(instanceId)) return RestartOutcome.Failed;
        var result = await tool(instanceId);
        if (result == ElevatedResult.Declined) return RestartOutcome.Declined;
        // A failed run can still have stopped the adapter, so it is looked at either way. Wi-Fi takes a while to join again.
        var up = false;
        for (var i = 0; i < 20; i++)
        {
            await wait(TimeSpan.FromSeconds(2), cancel);
            cancel.ThrowIfCancellationRequested();
            var now = (await probe.AdaptersAsync()).FirstOrDefault(a => a.Id == adapterId);
            up = now is { Up: true };
            if (now is not null && Connected(now))
                return result == ElevatedResult.Done ? RestartOutcome.Back : RestartOutcome.Failed;
        }
        return !up ? RestartOutcome.NotBack : result == ElevatedResult.Done ? RestartOutcome.NoAddress : RestartOutcome.Failed;
    }
}

/// <summary>The real answers, from documented Windows and .NET calls. Reads only.</summary>
internal sealed class SystemConnectionProbe : IConnectionProbe
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(8);

    public Task<IReadOnlyList<DoctorAdapter>> AdaptersAsync() => Task.Run<IReadOnlyList<DoctorAdapter>>(() =>
    {
        try
        {
            var route = RouteIndex();
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => Read(n, route))
                .OfType<DoctorAdapter>().ToList();
        }
        catch (NetworkInformationException ex)
        {
            AppLog.Write("Connection check, adapters: " + ex.Message);
            return [];
        }
    });

    private static DoctorAdapter? Read(NetworkInterface n, int? route)
    {
        try
        {
            var properties = n.GetIPProperties();
            var onRoute = route is { } index && Index(properties) == index;
            // Windows' own transition tunnels are up without carrying anything.
            if (n.NetworkInterfaceType == NetworkInterfaceType.Tunnel && !onRoute) return null;
            var text = n.Name + " " + n.Description;
            return new(n.Id, n.Name, n.OperationalStatus == OperationalStatus.Up, LooksLikeVpn(n.NetworkInterfaceType, text),
                Has(text, "Virtual", "Hyper-V", "VMware", "VirtualBox"), onRoute,
                [.. properties.UnicastAddresses.Select(a => a.Address)],
                [.. properties.GatewayAddresses.Select(g => g.Address).Where(a => !a.Equals(IPAddress.Any) && !a.Equals(IPAddress.IPv6Any))]);
        }
        catch (NetworkInformationException) { return null; } // the adapter went away while it was read
    }

    // 53 is "proprietary virtual", which WireGuard and others report.
    internal static bool LooksLikeVpn(NetworkInterfaceType type, string text) =>
        type is NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel || (int)type == 53
        || Has(text, "VPN", "WireGuard", "Wintun", "TAP-", "Tailscale", "ZeroTier", "AnyConnect", "PANGP");

    private static bool Has(string text, params string[] words) => words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static int? Index(IPInterfaceProperties properties)
    {
        try { return properties.GetIPv4Properties().Index; }
        catch (NetworkInformationException)
        {
            try { return properties.GetIPv6Properties().Index; }
            catch (NetworkInformationException) { return null; }
        }
    }

    [DllImport("iphlpapi.dll")]
    private static extern int GetBestInterfaceEx(byte[] destination, out int index);

    // A look into the routing table, nothing is sent: which adapter would an internet address go out through?
    private static int? RouteIndex()
    {
        foreach (var address in new[] { "1.1.1.1", "2606:4700:4700::1111" })
        {
            var socket = new IPEndPoint(IPAddress.Parse(address), 0).Serialize();
            var bytes = new byte[socket.Size];
            for (var i = 0; i < bytes.Length; i++) bytes[i] = socket[i];
            if (GetBestInterfaceEx(bytes, out var index) == 0) return index;
        }
        return null;
    }

    public Task<string?> ProxyAsync() => Task.Run(Proxy); // automatic proxy setup can take seconds

    private static string? Proxy()
    {
        try
        {
            var test = new Uri(ConnectionDoctor.TestUrl);
            var proxy = HttpClient.DefaultProxy;
            // Authority is host and port only: a user name or password in the setting is never shown.
            return !proxy.IsBypassed(test) && proxy.GetProxy(test) is { } through && through != test ? through.Authority : null;
        }
        catch (Exception ex) when (ex is UriFormatException or InvalidOperationException) { return null; }
    }

    public async Task<bool> PingAsync(IPAddress address, CancellationToken cancel)
    {
        try
        {
            using var ping = new Ping();
            for (var i = 0; i < 2; i++) // one lost packet on Wi-Fi is not a dead router
                if ((await ping.SendPingAsync(address, 2000).WaitAsync(cancel)).Status == IPStatus.Success) return true;
        }
        catch (Exception ex) when (ex is PingException or SocketException or InvalidOperationException) { }
        return false;
    }

    public async Task<bool> ResolveAsync(string host, CancellationToken cancel)
    {
        try { return (await Dns.GetHostAddressesAsync(host, cancel).WaitAsync(Limit, cancel)).Length > 0; }
        catch (Exception ex) when (ex is SocketException or TimeoutException) { return false; }
    }

    public async Task<PortalAnswer?> AskPortalAsync(CancellationToken cancel)
    {
        using var handler = Handler();
        return await AskAsync(handler, Limit, cancel);
    }

    internal static SocketsHttpHandler Handler() => new() { AllowAutoRedirect = false, UseCookies = false };

    /// <summary>One request for the test text. Only its first 64 bytes are read: the right answer is 22, a sign-in page is longer.</summary>
    internal static async Task<PortalAnswer?> AskAsync(HttpMessageHandler handler, TimeSpan limit, CancellationToken cancel)
    {
        using var client = new HttpClient(handler, disposeHandler: false);
        using var end = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        end.CancelAfter(limit);
        try
        {
            using var response = await client.GetAsync(ConnectionDoctor.TestUrl, HttpCompletionOption.ResponseHeadersRead, end.Token);
            var buffer = new byte[64];
            await using var body = await response.Content.ReadAsStreamAsync(end.Token);
            var read = await body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, end.Token);
            return new((int)response.StatusCode, Encoding.ASCII.GetString(buffer, 0, read));
        }
        catch (Exception ex) when (ex is HttpRequestException or System.IO.IOException
            || ex is OperationCanceledException && !cancel.IsCancellationRequested)
        {
            return null;
        }
    }

    // Win32_NetworkAdapter is the documented way from an interface's GUID to its device. System.Management is already used.
    public Task<string?> DeviceInstanceIdAsync(string adapterId) => Task.Run(() =>
    {
        if (!Guid.TryParse(adapterId, out var guid)) return null; // nothing else goes into the query
        try
        {
            using var search = new ManagementObjectSearcher($"SELECT PNPDeviceID FROM Win32_NetworkAdapter WHERE GUID='{guid.ToString("B").ToUpperInvariant()}'");
            using var found = search.Get();
            foreach (var adapter in found)
                using (adapter) return adapter["PNPDeviceID"] as string;
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            AppLog.Write("Connection check, device id: " + ex.Message);
        }
        return null;
    });
}
