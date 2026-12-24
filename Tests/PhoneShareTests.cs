using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>A share that listens on this computer's own loopback address only; the "phone" is the test.</summary>
public sealed class PhoneShareTests : IDisposable
{
    private const int FileSize = 32 * 1024 * 1024; // more than the connection can buffer, so the sender really waits for the phone

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dh-phone");

    public void Dispose() => _folder.Delete(true);

    private PhoneShare Share()
    {
        var file = Path.Combine(_folder.FullName, "big.bin");
        using (var stream = File.Create(file)) stream.SetLength(FileSize);
        var share = new PhoneShare([file], Path.Combine(_folder.FullName, "in"));
        return share;
    }

    private static async Task<(TcpClient Client, NetworkStream Stream)> Send(PhoneShare share, string method, string path, int length = -1)
    {
        var url = new Uri(share.Url);
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, url.Port);
        var stream = client.GetStream();
        var head = $"{method} {url.AbsolutePath}{path} HTTP/1.1\r\nHost: x\r\n" + (length < 0 ? "" : $"Content-Length: {length}\r\n") + "\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
        return (client, stream);
    }

    /// <summary>Reads the rest of the answer, pausing now and then like a slow phone; returns the bytes read.</summary>
    private static async Task<long> Drain(NetworkStream stream, int every = int.MaxValue, int pause = 0)
    {
        var buffer = new byte[64 * 1024];
        long total = 0, next = every;
        while (true)
        {
            int read;
            try { read = await stream.ReadAsync(buffer); }
            catch (IOException) { return total; } // cut off
            if (read == 0) return total;
            total += read;
            if (total >= next) { next += every; await Task.Delay(pause); }
        }
    }

    private static DateTime MuchLater => DateTime.UtcNow + TimeSpan.FromHours(1);

    private static async Task UntilExpirable(PhoneShare share)
    {
        for (var i = 0; i < 500 && !share.Expired(MuchLater); i++) await Task.Delay(20);
        Assert.True(share.Expired(MuchLater));
    }

    [Fact]
    public async Task ADownloadThatIsStillRunningKeepsTheShareOpen()
    {
        using var share = Share();
        share.Start("127.0.0.1");
        var (client, stream) = await Send(share, "GET", "/f/0");
        using (client)
        {
            Assert.True(await stream.ReadAsync(new byte[100]) > 0); // it has begun
            Assert.False(share.Expired(MuchLater));
            await Drain(stream);
        }
        await UntilExpirable(share);
        Assert.False(share.Expired(DateTime.UtcNow)); // the quiet time starts when the transfer ends
    }

    [Fact]
    public async Task AnUploadThatIsStillRunningKeepsTheShareOpen()
    {
        using var share = Share();
        share.Start("127.0.0.1");
        var (client, stream) = await Send(share, "PUT", "/up?name=a.txt", 10);
        using (client)
        {
            await stream.WriteAsync("12345"u8.ToArray());
            for (var i = 0; i < 500 && share.Expired(MuchLater); i++) await Task.Delay(20); // until the request has arrived
            await Task.Delay(100);
            Assert.False(share.Expired(MuchLater));
            await stream.WriteAsync("67890"u8.ToArray());
            await Drain(stream);
        }
        await UntilExpirable(share);
        Assert.Equal("1234567890", File.ReadAllText(Path.Combine(share.Folder, "a.txt")));
    }

    [Fact]
    public async Task AMovingDownloadMayTakeLongerThanTheStallLimit()
    {
        using var share = Share();
        share.StallLimit = TimeSpan.FromSeconds(2);
        share.Start("127.0.0.1");
        var (client, stream) = await Send(share, "GET", "/f/0");
        using (client) Assert.True(await Drain(stream, every: 2 * 1024 * 1024, pause: 250) > FileSize); // 16 pauses: over 4 seconds
    }

    [Fact]
    public async Task AnUploadThatStopsMovingIsDropped()
    {
        using var share = Share();
        share.StallLimit = TimeSpan.FromSeconds(1);
        share.Start("127.0.0.1");
        var (client, stream) = await Send(share, "PUT", "/up?name=stuck.txt", 10);
        using (client)
        {
            await stream.WriteAsync("12345"u8.ToArray());
            await Drain(stream).WaitAsync(TimeSpan.FromSeconds(20)); // the share gives up on it
        }
        await UntilExpirable(share);
        Assert.Empty(Directory.GetFiles(share.Folder)); // and keeps no half file
    }

    [Fact]
    public async Task AMovingUploadMayTakeLongerThanTheStallLimit()
    {
        using var share = Share();
        share.StallLimit = TimeSpan.FromSeconds(2);
        share.Start("127.0.0.1");
        var (client, stream) = await Send(share, "PUT", "/up?name=slow.txt", 12);
        using (client)
        {
            for (var i = 0; i < 12; i++)
            {
                await Task.Delay(300);
                await stream.WriteAsync("x"u8.ToArray());
            }
            await Drain(stream);
        }
        Assert.Equal(new string('x', 12), File.ReadAllText(Path.Combine(share.Folder, "slow.txt")));
    }
}
