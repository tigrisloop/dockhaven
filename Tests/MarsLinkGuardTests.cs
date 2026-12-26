using System.Net;
using System.Net.Sockets;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>A link from an answer may only go to the public internet over https: never this PC, never the local network.</summary>
public sealed class MarsLinkGuardTests
{
    private static Task<IPAddress[]> Resolves(params string[] addresses) => Task.FromResult(addresses.Select(IPAddress.Parse).ToArray());

    private static Task<Uri?> Check(string? link, string[]? dns = null, (string, int)[]? here = null) => LinkGuard.AllowedAsync(link, default,
        (_, _) => Resolves(dns ?? ["93.184.215.14"]),
        (here ?? []).Select(h => (IPAddress.Parse(h.Item1), h.Item2)).ToArray());

    [Theory]
    [InlineData("https://example.com/a?b=1#c")]
    [InlineData("https://sub.example.co.uk:8443/")]
    [InlineData("https://93.184.215.14/")]
    [InlineData("https://[2606:2800:21f:cb07:6820:80da:af6b:8b2c]/")]
    [InlineData("HTTPS://EXAMPLE.COM/")]
    public async Task APublicHttpsLinkPasses(string link) => Assert.NotNull(await Check(link));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a link")]
    [InlineData("/relative")]
    [InlineData("http://example.com/")]
    [InlineData("file:///c:/windows/notepad.exe")]
    [InlineData("ms-settings:privacy")]
    [InlineData("javascript:alert(1)")]
    [InlineData(@"\\server\share\x")]
    [InlineData("https://user:password@example.com/")]
    [InlineData("https://example.com@127.0.0.1/")]
    [InlineData("https://exa mple.com/")]
    [InlineData(@"https://example.com\@127.0.0.1/")]
    [InlineData("https://example.com/\nx")]
    public async Task AnythingElseIsRefused(string? link) => Assert.Null(await Check(link));

    [Theory]
    [InlineData("https://localhost/")]
    [InlineData("https://LOCALHOST./")]
    [InlineData("https://api.localhost/")]
    [InlineData("https://router/")]
    [InlineData("https://nas.local/")]
    [InlineData("https://db.internal/")]
    [InlineData("https://tv.lan/")]
    [InlineData("https://box.home.arpa/")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("https://127.1/")]
    [InlineData("https://2130706433/")]
    [InlineData("https://0x7f000001/")]
    [InlineData("https://0.0.0.0/")]
    [InlineData("https://10.1.2.3/")]
    [InlineData("https://172.16.0.1/")]
    [InlineData("https://172.31.255.255/")]
    [InlineData("https://192.168.1.1/admin")]
    [InlineData("https://169.254.169.254/latest")]
    [InlineData("https://100.64.0.1/")]
    [InlineData("https://224.0.0.1/")]
    [InlineData("https://255.255.255.255/")]
    [InlineData("https://[::1]/")]
    [InlineData("https://[::]/")]
    [InlineData("https://[fe80::1]/")]
    [InlineData("https://[fd00::1]/")]
    [InlineData("https://[::ffff:192.168.1.1]/")]
    [InlineData("https://[64:ff9b::7f00:1]/")]
    [InlineData("https://[2002:c0a8:101::1]/")]
    public async Task ThisPcAndTheLocalNetworkAreRefusedByNameAndByAddress(string link) => Assert.Null(await Check(link));

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("192.168.0.10")]
    [InlineData("fd12::5")]
    public async Task APublicNameThatPointsInsideIsRefused(string address) => Assert.Null(await Check("https://example.com/", ["93.184.215.14", address]));

    [Fact]
    public async Task ANameThatCannotBeResolvedIsRefused()
    {
        Assert.Null(await LinkGuard.AllowedAsync("https://example.com/", default, (_, _) => throw new SocketException(), []));
        Assert.Null(await LinkGuard.AllowedAsync("https://example.com/", default, (_, _) => Task.FromResult(Array.Empty<IPAddress>()), []));
    }

    [Theory]
    [InlineData("https://[2a02:1234:5678:9::1]/", "2a02:1234:5678:9:aaaa:bbbb:cccc:dddd", 64)] // a neighbour behind the same router
    [InlineData("https://81.2.3.4/", "81.2.3.4", 32)]                                       // this PC's own public address
    [InlineData("https://81.2.3.9/", "81.2.3.4", 24)]
    public async Task APublicAddressOfThisPcOrItsOwnSubnetIsRefused(string link, string mine, int prefix) => Assert.Null(await Check(link, here: [(mine, prefix)]));

    [Fact]
    public async Task AnOddlyWideSubnetDoesNotRefuseTheInternet() => Assert.NotNull(await Check("https://93.184.215.14/", here: [("81.2.3.4", 0)]));

    [Fact]
    public async Task WhatComesBackIsTheAddressThatWasJudged()
    {
        var allowed = await Check("HTTPS://Example.COM/a/../b");
        Assert.Equal("https://example.com/b", allowed!.AbsoluteUri);
    }
}
