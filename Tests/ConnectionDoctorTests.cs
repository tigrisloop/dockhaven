using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>Made-up answers only: no test reads, asks or changes anything of this PC's network.</summary>
public sealed class ConnectionDoctorTests
{
    private const string Device = @"PCI\VEN_8086&DEV_2723&SUBSYS_00848086&REV_1A\3&11583659&0&FB";

    private static DoctorAdapter Adapter(string id = "wifi", bool up = true, bool vpn = false, bool route = true,
        string address = "192.168.1.20", string? gateway = "192.168.1.1", bool isVirtual = false) =>
        new(id, id, up, vpn, isVirtual, route, [IPAddress.Parse(address)], gateway is null ? [] : [IPAddress.Parse(gateway)]);

    private static readonly PortalAnswer Good = new(200, "Microsoft Connect Test");

    private sealed class Fake : IConnectionProbe
    {
        internal List<DoctorAdapter> List = [Adapter()];
        internal string? ProxyHost;
        internal bool Pings = true, Resolves = true;
        internal PortalAnswer? Portal = Good;
        internal string? Id = Device;
        internal readonly List<string> Calls = [];
        internal readonly List<IPAddress> Pinged = [];

        public Task<IReadOnlyList<DoctorAdapter>> AdaptersAsync() { Calls.Add("adapters"); return Task.FromResult<IReadOnlyList<DoctorAdapter>>([.. List]); }
        public Task<string?> ProxyAsync() => Task.FromResult(ProxyHost);
        public Task<bool> PingAsync(IPAddress address, CancellationToken cancel) { Calls.Add("ping"); Pinged.Add(address); return Task.FromResult(Pings); }
        public Task<bool> ResolveAsync(string host, CancellationToken cancel) { Calls.Add("resolve " + host); return Task.FromResult(Resolves); }
        public Task<PortalAnswer?> AskPortalAsync(CancellationToken cancel) { Calls.Add("portal"); return Task.FromResult(Portal); }
        public Task<string?> DeviceInstanceIdAsync(string adapterId) { Calls.Add("id " + adapterId); return Task.FromResult(Id); }
    }

    private static DoctorReport Check(Fake fake) => ConnectionDoctor.CheckAsync(fake, default).GetAwaiter().GetResult();

    private static DoctorLine Line(DoctorReport report, DoctorStep step) => report.Lines.First(l => l.Step == step);

    [Fact]
    public void EverythingFineIsFiveGoodStepsAndNoFix()
    {
        var report = Check(new Fake());

        Assert.Equal([DoctorStep.Adapter, DoctorStep.Router, DoctorStep.Names, DoctorStep.Internet, DoctorStep.SignIn], report.Lines.Select(l => l.Step));
        Assert.All(report.Lines, l => Assert.Equal(DoctorState.Ok, l.State));
        Assert.False(report.CanFlush);
        Assert.Null(report.RestartId);
    }

    [Fact]
    public void OnlyTheWindowsTestNameIsLookedUp() =>
        Assert.Contains("resolve www.msftconnecttest.com", Run(new Fake()).Calls);

    private static Fake Run(Fake fake) { Check(fake); return fake; }

    [Fact]
    public void WithoutAConnectedAdapterNothingIsAsked()
    {
        var fake = new Fake { List = [Adapter(up: false)] };
        var report = Check(fake);

        Assert.Equal("DoctorAdapterNone", Assert.Single(report.Lines).Key);
        Assert.Equal(["adapters"], fake.Calls);
        Assert.Null(report.RestartId);
    }

    [Fact]
    public void AFilterEntryWithoutAnyAddressIsNotAnAdapter()
    {
        // Windows lists its filter drivers as interfaces that are up and have no address at all.
        var entry = new DoctorAdapter("Wi-Fi-WFP filter", "Wi-Fi-WFP filter", true, false, false, false, [], []);
        var report = Check(new Fake { List = [entry, Adapter(up: false)] });

        Assert.Equal("DoctorAdapterNone", Assert.Single(report.Lines).Key);
    }

    [Theory]
    [InlineData("169.254.10.2")]
    [InlineData("fe80::1")]
    public void AnAdapterWithoutAnAddressStopsTheCheckAndOffersARestart(string address)
    {
        var fake = new Fake { List = [Adapter(address: address, gateway: null)] };
        var report = Check(fake);

        var line = Assert.Single(report.Lines);
        Assert.Equal(("DoctorAdapterNoAddress", DoctorState.Failed, "wifi"), (line.Key, line.State, line.Arg));
        Assert.DoesNotContain("portal", fake.Calls);
        Assert.Equal(Device, report.RestartId);
    }

    [Fact]
    public void AnIpv6OnlyNetworkIsCheckedThroughItsIpv6Router()
    {
        var fake = new Fake { List = [Adapter(address: "2001:db8::20", gateway: "fe80::1")] };

        Assert.All(Check(fake).Lines, l => Assert.Equal(DoctorState.Ok, l.State));
        Assert.Equal(IPAddress.Parse("fe80::1"), Assert.Single(fake.Pinged));
    }

    [Fact]
    public void TheAdapterWindowsSendsThroughIsTheOneUsed()
    {
        var fake = new Fake { List = [Adapter("cable", route: false), Adapter("wifi")] };
        var report = Check(fake);

        Assert.Equal("wifi", report.Adapter!.Id);
        Assert.Equal(("DoctorSeveral", DoctorState.Note, "wifi"), report.Lines.Where(l => l.Key == "DoctorSeveral").Select(l => (l.Key, l.State, l.Arg)).Single());
    }

    [Fact]
    public void WithoutARouteARealAdapterWithARouterComesFirst() =>
        Assert.Equal("wifi", ConnectionDoctor.Pick([
            Adapter("switch", route: false, gateway: null, isVirtual: true),
            Adapter("vpn", route: false, vpn: true),
            Adapter("cable", route: false, gateway: null),
            Adapter("wifi", route: false)])!.Id);

    [Fact]
    public void AVpnIsNamed()
    {
        var report = Check(new Fake { List = [Adapter("Office VPN", vpn: true, gateway: null), Adapter(route: false)] });

        Assert.Equal("Office VPN", report.Lines.Single(l => l.Key == "DoctorVpn").Arg);
        Assert.Equal(("DoctorRouterNone", DoctorState.Note), (Line(report, DoctorStep.Router).Key, Line(report, DoctorStep.Router).State));
    }

    [Fact]
    public void ARouterThatIgnoresPingsIsANoteWhenTheLaterStepsPass()
    {
        var report = Check(new Fake { Pings = false });

        Assert.Equal(("DoctorRouterSilent", DoctorState.Note), (Line(report, DoctorStep.Router).Key, Line(report, DoctorStep.Router).State));
        Assert.Null(report.RestartId);
    }

    [Fact]
    public void ASilentRouterWithNoInternetIsAFault()
    {
        var report = Check(new Fake { Pings = false, Portal = null });

        Assert.Equal(("DoctorRouterDown", DoctorState.Failed), (Line(report, DoctorStep.Router).Key, Line(report, DoctorStep.Router).State));
        Assert.Equal("DoctorInternetNone", Line(report, DoctorStep.Internet).Key);
        Assert.Equal(Device, report.RestartId);
    }

    [Fact]
    public void NoRouterAndNoInternetIsAFault()
    {
        var report = Check(new Fake { List = [Adapter(gateway: null)], Portal = null });

        Assert.Equal(("DoctorRouterMissing", DoctorState.Failed), (Line(report, DoctorStep.Router).Key, Line(report, DoctorStep.Router).State));
    }

    [Fact]
    public void NamesThatCannotBeLookedUpOfferAFlushAndLeaveTheInternetUnjudged()
    {
        var report = Check(new Fake { Resolves = false, Portal = null });

        Assert.Equal(("DoctorNamesFailed", DoctorState.Failed), (Line(report, DoctorStep.Names).Key, Line(report, DoctorStep.Names).State));
        Assert.Equal(("DoctorInternetUnknown", DoctorState.Skipped), (Line(report, DoctorStep.Internet).Key, Line(report, DoctorStep.Internet).State));
        Assert.True(report.CanFlush);
        Assert.Equal(Device, report.RestartId);
    }

    [Fact]
    public void BehindAProxyAFailedLookUpIsANoteWhenTheTestAnswers()
    {
        var report = Check(new Fake { ProxyHost = "proxy.example:8080", Resolves = false });

        Assert.Equal("proxy.example:8080", report.Lines.Single(l => l.Key == "DoctorProxy").Arg);
        Assert.Equal(("DoctorNamesProxy", DoctorState.Note), (Line(report, DoctorStep.Names).Key, Line(report, DoctorStep.Names).State));
        Assert.False(report.CanFlush);
    }

    [Theory]
    [InlineData(302, "")]
    [InlineData(307, "")]
    [InlineData(511, "")]
    [InlineData(200, "<html>Welcome to the hotel</html>")]
    [InlineData(200, "Microsoft Connect Test and more")]
    public void ASignInPageIsSaidAndNoRestartIsOffered(int status, string body)
    {
        var report = Check(new Fake { Portal = new(status, body) });

        Assert.Equal(("DoctorSignInNeeded", DoctorState.Failed), (Line(report, DoctorStep.SignIn).Key, Line(report, DoctorStep.SignIn).State));
        Assert.Equal("DoctorInternetBlocked", Line(report, DoctorStep.Internet).Key);
        Assert.Null(report.RestartId);
    }

    [Fact]
    public void AProxyThatWantsASignInIsSaid()
    {
        var report = Check(new Fake { Portal = new(407, "") });

        Assert.Equal("DoctorInternetProxy", Line(report, DoctorStep.Internet).Key);
        Assert.DoesNotContain(report.Lines, l => l.Step == DoctorStep.SignIn);
        Assert.Null(report.RestartId);
    }

    [Fact]
    public void AnErrorAnswerIsSaidWithItsNumber()
    {
        var line = Line(Check(new Fake { Portal = new(503, "") }), DoctorStep.Internet);

        Assert.Equal(("DoctorInternetError", DoctorState.Failed, "503"), (line.Key, line.State, line.Arg));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("PCI")]
    [InlineData(@"PCI\VEN_8086\1"" /remove-device x")]
    [InlineData(@"PCI\VEN_8086\1 /reboot")]
    public void AnIdOfTheWrongFormNeverReachesTheTool(string? id)
    {
        var fake = new Fake { Id = id, Pings = false, Portal = null };
        Assert.Null(Check(fake).RestartId);

        var called = false;
        var result = Restart(fake, id!, _ => { called = true; return Task.FromResult(ElevatedResult.Done); });
        Assert.False(called);
        Assert.Equal(RestartOutcome.Failed, result);
    }

    private static RestartOutcome Restart(Fake fake, string id, Func<string, Task<ElevatedResult>> tool, List<TimeSpan>? waits = null) =>
        ConnectionDoctor.RestartAsync(fake, "wifi", id, tool, (time, _) => { waits?.Add(time); return Task.CompletedTask; }, default)
            .GetAwaiter().GetResult();

    [Fact]
    public void ANoChangesNothingAndWaitsForNothing()
    {
        var fake = new Fake();
        var waits = new List<TimeSpan>();

        Assert.Equal(RestartOutcome.Declined, Restart(fake, Device, _ => Task.FromResult(ElevatedResult.Declined), waits));
        Assert.Empty(waits);
    }

    [Fact]
    public void AfterTheRestartItWaitsUntilTheAdapterHasAnAddressAgain()
    {
        var fake = new Fake { List = [Adapter(up: false)] };
        var waits = new List<TimeSpan>();
        string? asked = null;

        var result = ConnectionDoctor.RestartAsync(fake, "wifi", Device, id => { asked = id; return Task.FromResult(ElevatedResult.Done); },
            (time, _) =>
            {
                waits.Add(time);
                if (waits.Count == 2) fake.List = [Adapter(address: "169.254.1.1")];
                if (waits.Count == 3) fake.List = [Adapter()];
                return Task.CompletedTask;
            }, default).GetAwaiter().GetResult();

        Assert.Equal(RestartOutcome.Back, result);
        Assert.Equal(Device, asked);
        Assert.Equal(3, waits.Count);
    }

    [Theory]
    [InlineData((int)ElevatedResult.Done)]
    [InlineData((int)ElevatedResult.Failed)]
    public void AnAdapterThatStaysAwayIsSaidAfterALimitedWait(int result)
    {
        var fake = new Fake { List = [Adapter("other")] };
        var waits = new List<TimeSpan>();

        Assert.Equal(RestartOutcome.NotBack, Restart(fake, Device, _ => Task.FromResult((ElevatedResult)result), waits));
        Assert.InRange(waits.Sum(w => w.TotalSeconds), 20, 90);
    }

    [Fact]
    public void AFailedRestartWithTheAdapterStillThereIsAFailure() =>
        Assert.Equal(RestartOutcome.Failed, Restart(new Fake(), Device, _ => Task.FromResult(ElevatedResult.Failed)));

    [Fact]
    public void ClosingTheWindowEndsTheCheck()
    {
        using var closed = new CancellationTokenSource();
        closed.Cancel();
        var fake = new Fake();

        Assert.ThrowsAny<OperationCanceledException>(() => ConnectionDoctor.CheckAsync(fake, closed.Token).GetAwaiter().GetResult());
        Assert.DoesNotContain("portal", fake.Calls);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AVirtualSwitchOrIdleVpnWithoutRouteOrRouterIsNotAConnection(bool isVirtual, bool vpn)
    {
        var host = Adapter("host", route: false, gateway: null, isVirtual: isVirtual, vpn: vpn);
        var report = Check(new Fake { List = [host, Adapter(up: false)] });

        Assert.Equal("DoctorAdapterNone", Assert.Single(report.Lines).Key);
    }

    [Theory]
    [InlineData("192.168.1.20")]
    [InlineData("169.254.3.3")]
    public void AVpnIsNeverRestarted(string address)
    {
        var report = Check(new Fake { List = [Adapter("vpn", vpn: true, address: address)], Portal = null });

        Assert.Contains(report.Lines, l => l.State == DoctorState.Failed);
        Assert.Null(report.RestartId);
    }

    [Theory]
    [InlineData("Ethernet 3 Cisco AnyConnect Secure Mobility Client Virtual Miniport Adapter", true)]
    [InlineData("Ethernet 4 PANGP Virtual Ethernet Adapter", true)]
    [InlineData("Wi-Fi Intel(R) Wi-Fi 6 AX200 160MHz", false)]
    public void VpnAdaptersAreKnownByName(string text, bool vpn) =>
        Assert.Equal(vpn, SystemConnectionProbe.LooksLikeVpn(System.Net.NetworkInformation.NetworkInterfaceType.Ethernet, text));

    [Theory]
    [InlineData((int)ElevatedResult.Done, (int)RestartOutcome.NoAddress)]
    [InlineData((int)ElevatedResult.Failed, (int)RestartOutcome.Failed)]
    public void AnAdapterThatIsBackWithoutAnAddressIsSaidSo(int tool, int outcome)
    {
        var fake = new Fake { List = [Adapter(address: "169.254.1.1", gateway: null)] };

        Assert.Equal((RestartOutcome)outcome, Restart(fake, Device, _ => Task.FromResult((ElevatedResult)tool)));
    }

    [Fact]
    public void WithoutIpv4ASilentTestAddressIsNotAVerdict()
    {
        var report = Check(new Fake { List = [Adapter(address: "2001:db8::20", gateway: "fe80::1")], Pings = false, Portal = null });

        Assert.Equal(("DoctorInternetIpv6", DoctorState.Skipped), (Line(report, DoctorStep.Internet).Key, Line(report, DoctorStep.Internet).State));
        Assert.Equal(("DoctorRouterUnsure", DoctorState.Note), (Line(report, DoctorStep.Router).Key, Line(report, DoctorStep.Router).State));
        Assert.Null(report.RestartId);
    }

    [Fact]
    public void ASilentRouterIsOnlyANoteWhenTheInternetWasNotTested()
    {
        var report = Check(new Fake { Pings = false, Resolves = false, Portal = null });

        Assert.Equal(("DoctorRouterUnsure", DoctorState.Note), (Line(report, DoctorStep.Router).Key, Line(report, DoctorStep.Router).State));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AProxyThatDoesNotAnswerIsSaid(bool resolves)
    {
        var report = Check(new Fake { ProxyHost = "proxy.example:8080", Resolves = resolves, Portal = null });

        var line = Line(report, DoctorStep.Internet);
        Assert.Equal(("DoctorProxySilent", DoctorState.Failed, "proxy.example:8080"), (line.Key, line.State, line.Arg));
    }

    [Fact]
    public void AVpnAdapterThatIsNotConnectedIsNotCalledOn()
    {
        var idle = Adapter("Old VPN", vpn: true, route: false, address: "169.254.5.5", gateway: null);

        Assert.DoesNotContain(Check(new Fake { List = [Adapter(), idle] }).Lines, l => l.Key == "DoctorVpn");
    }

    private sealed class Answer(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        internal readonly List<string> Asked = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add($"{request.Method} {request.RequestUri}");
            return send(request, cancellationToken);
        }
    }

    private static PortalAnswer? Ask(HttpMessageHandler handler, TimeSpan? limit = null) =>
        SystemConnectionProbe.AskAsync(handler, limit ?? TimeSpan.FromSeconds(5), default).GetAwaiter().GetResult();

    private sealed class Endless : Stream
    {
        internal long Given;
        public override int Read(byte[] buffer, int offset, int count) { Array.Fill(buffer, (byte)'a', offset, count); Given += count; return count; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void ThePortalTestAsksOneAddressOnceAndKeepsOnlyTheStartOfTheAnswer()
    {
        var body = new Endless();
        var handler = new Answer((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) }));

        var answer = Ask(handler)!;

        Assert.Equal("GET http://www.msftconnecttest.com/connecttest.txt", Assert.Single(handler.Asked));
        Assert.Equal(200, answer.Status);
        Assert.InRange(answer.Body.Length, 23, 64);
        Assert.InRange(body.Given, 1, 100_000);
    }

    [Fact]
    public void NoAnswerInTimeOrNoConnectionIsNoAnswer()
    {
        Assert.Null(Ask(new Answer(async (_, cancel) => { await Task.Delay(Timeout.Infinite, cancel); return new(); }), TimeSpan.FromMilliseconds(50)));
        Assert.Null(Ask(new Answer((_, _) => throw new HttpRequestException("no route"))));
    }

    [Fact]
    public void TheRealHandlerFollowsNoRedirectAndKeepsNoCookies()
    {
        using var handler = SystemConnectionProbe.Handler();

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.Null(handler.Credentials);
    }

    [Fact]
    public void EveryTextOfTheDoctorExistsInThreeLanguages()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root!, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        var used = new[] { "Services/ConnectionDoctor.cs", "ConnectionDoctorWindow.cs", "Widgets/InternetWidget.cs" }
            .SelectMany(file => Regex.Matches(File.ReadAllText(Path.Combine(root!, file)), "\"(Doctor[A-Za-z0-9]+)\"").Select(m => m.Groups[1].Value))
            .ToHashSet();
        var pending = Path.Combine(root!, "tools", "pending-strings", "F44.json");
        var texts = File.Exists(pending)
            ? JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(pending))!
            : [];

        Assert.NotEmpty(used);
        Assert.Empty(used.Where(key => !texts.ContainsKey(key) && !UiText.EnglishTexts.ContainsKey(key)));
        foreach (var (key, text) in texts)
        {
            Assert.Contains(key, used);
            var holes = Holes(text["en"]);
            Assert.Equal(holes, Holes(text["tr"]));
            Assert.Equal(holes, Holes(text["ar"]));
            Assert.Matches("\\p{IsArabic}", text["ar"]);
        }
        Assert.Contains("Microsoft", texts.TryGetValue("DoctorIntro", out var intro) ? intro["en"] : UiText.EnglishTexts["DoctorIntro"]);
    }

    private static string Holes(string text) => string.Join(',', Regex.Matches(text, @"\{\d\}").Select(m => m.Value).Order());
}
