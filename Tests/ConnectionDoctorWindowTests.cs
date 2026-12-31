using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The window with made-up answers and fixes: nothing is asked, flushed, restarted or shown on screen.</summary>
[Collection("UiText")]
public sealed class ConnectionDoctorWindowTests
{
    private sealed class Fake : IConnectionProbe
    {
        internal bool Resolves = true;
        internal PortalAnswer? Portal = new(200, "Microsoft Connect Test");
        internal bool Up = true;
        internal int Portals, Calls, Flushes, Restarts;
        internal bool Yes = true;
        internal ElevatedResult Tool = ElevatedResult.Done;
        internal bool Lost; // the restart leaves the adapter off
        internal string Address = "192.168.1.20";
        internal Action? DuringPortal, DuringRestart, AfterYes, DuringWait;

        public Task<IReadOnlyList<DoctorAdapter>> AdaptersAsync()
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<DoctorAdapter>>(
                [new("a", "Wi-Fi", Up, false, false, true, [IPAddress.Parse(Address)], [IPAddress.Parse("192.168.1.1")])]);
        }
        public Task<string?> ProxyAsync() => Task.FromResult<string?>(null);
        public Task<bool> PingAsync(IPAddress address, CancellationToken cancel) => Task.FromResult(true);
        public Task<bool> ResolveAsync(string host, CancellationToken cancel) => Task.FromResult(Resolves);
        public Task<PortalAnswer?> AskPortalAsync(CancellationToken cancel) { Portals++; DuringPortal?.Invoke(); return Task.FromResult(Portal); }
        public Task<string?> DeviceInstanceIdAsync(string adapterId) => Task.FromResult<string?>(@"PCI\VEN_1&DEV_2\3&4");

        internal ConnectionDoctorWindow Window() => new(this,
            _ => Yes,
            () => { Flushes++; Resolves = true; return Task.FromResult(true); },
            (_, _, agreed) =>
            {
                Restarts++;
                DuringRestart?.Invoke();
                if (Tool != ElevatedResult.Declined) agreed();
                AfterYes?.Invoke();
                if (Lost) Up = false;
                return Task.FromResult(Tool);
            },
            (_, _) => { DuringWait?.Invoke(); return Task.CompletedTask; });
    }

    private static void Run(Func<Fake, ConnectionDoctorWindow, Task> test)
    {
        TestApplication.Ensure();
        Sta.Run(() =>
        {
            var fake = new Fake();
            test(fake, fake.Window()).GetAwaiter().GetResult();
        });
    }

    [Fact]
    public void NothingIsAskedBeforeStart() => Run((fake, window) =>
    {
        Assert.Equal(0, fake.Calls);
        Assert.Equal(0, fake.Portals);
        Assert.Empty(window.Lines);
        Assert.False(window.OffersFlush);
        Assert.False(window.OffersRestart);
        return Task.CompletedTask;
    });

    [Fact]
    public void AGoodConnectionShowsItsStepsAndNoFix() => Run(async (_, window) =>
    {
        await window.Check();

        Assert.Equal(5, window.Lines.Count);
        Assert.False(window.OffersFlush);
        Assert.False(window.OffersRestart);
    });

    [Fact]
    public void TheFlushAsksFirstAndAfterAYesChecksAgain() => Run(async (fake, window) =>
    {
        fake.Resolves = false;
        await window.Check();
        Assert.True(window.OffersFlush);

        fake.Yes = false;
        await window.Flush();
        Assert.Equal(0, fake.Flushes);

        fake.Yes = true;
        await window.Flush();
        Assert.Equal(1, fake.Flushes);
        Assert.Equal(1, fake.Portals); // not asked while the name could not be looked up
        Assert.False(window.OffersFlush);
    });

    [Fact]
    public void ARefusedRestartChecksNothingAgain() => Run(async (fake, window) =>
    {
        fake.Portal = null;
        fake.Tool = ElevatedResult.Declined;
        await window.Check();
        Assert.True(window.OffersRestart);

        await window.Restart();

        Assert.Equal(1, fake.Restarts);
        Assert.Equal(1, fake.Portals);
        Assert.Equal(UiText.Get("DoctorRestartDeclined"), window.Status);
    });

    [Fact]
    public void AfterARestartItChecksAgain() => Run(async (fake, window) =>
    {
        fake.Portal = null;
        await window.Check();

        await window.Restart();

        Assert.Equal(2, fake.Portals);
        Assert.Equal(UiText.Get("DoctorRestartBack"), window.Status);
    });

    [Fact]
    public void AnAdapterThatDoesNotComeBackIsSaid() => Run(async (fake, window) =>
    {
        fake.Portal = null;
        await window.Check();
        fake.Lost = true;

        await window.Restart();

        Assert.Equal(UiText.Format("DoctorRestartLost", "Wi-Fi"), window.Status);
    });

    [Fact]
    public void RestartingIsSaidOnlyAfterTheYes() => Run(async (fake, window) =>
    {
        fake.Portal = null;
        await window.Check();
        string? before = null, after = null;
        fake.DuringRestart = () => before = window.Status;
        fake.AfterYes = () => after = window.Status;

        await window.Restart();

        Assert.NotEqual(UiText.Get("DoctorRestarting"), before);
        Assert.Equal(UiText.Get("DoctorRestarting"), after);
    });

    [Fact]
    public void AnAdapterBackWithoutAnAddressIsSaid() => Run(async (fake, window) =>
    {
        fake.Portal = null;
        await window.Check();
        fake.AfterYes = () => fake.Address = "169.254.7.7";

        await window.Restart();

        Assert.Equal(UiText.Format("DoctorRestartNoAddress", "Wi-Fi"), window.Status);
    });

    [Fact]
    public void StopEndsARunningCheck() => Run(async (fake, window) =>
    {
        var offered = false;
        fake.DuringPortal = () => { offered = window.OffersStop; window.Stop(); };

        await window.Check();

        Assert.True(offered);
        Assert.False(window.OffersStop);
        Assert.Empty(window.Lines);
        Assert.Equal(UiText.Get("DoctorStopped"), window.Status);
    });

    [Fact]
    public void StopEndsTheWaitAfterARestart() => Run(async (fake, window) =>
    {
        fake.Portal = null;
        await window.Check();
        fake.DuringWait = window.Stop;

        await window.Restart();

        Assert.Equal(1, fake.Portals);
        Assert.Equal(UiText.Get("DoctorRestartStopped"), window.Status);
        Assert.False(window.OffersStop);
    });

    /// <summary>Set DOCTOR_RENDER to a folder to get pictures of the window in the three languages.</summary>
    [Fact]
    public void Pictures()
    {
        var folder = Environment.GetEnvironmentVariable("DOCTOR_RENDER");
        if (string.IsNullOrEmpty(folder)) return;
        var use = Type.GetType("Dockhaven.Tests.PendingTexts")?.GetMethod("Use", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        try
        {
            foreach (var code in new[] { "en", "tr", "ar" })
            {
                TestApplication.Ensure();
                Sta.Run(() =>
                {
                    use?.Invoke(null, [code]);
                    var fake = new Fake { Resolves = false, Portal = null };
                    var window = fake.Window();
                    window.Check().GetAwaiter().GetResult();
                    var content = (FrameworkElement)window.Content;
                    window.Content = null;
                    var frame = new System.Windows.Controls.Border
                    {
                        Child = content, Width = 520, Height = 520, FlowDirection = UiText.Current.FlowDirection,
                        Background = window.Background ?? Brushes.White
                    };
                    frame.Resources.MergedDictionaries.Add(window.Resources);
                    System.Windows.Documents.TextElement.SetForeground(frame, window.Foreground);
                    frame.Measure(new Size(520, 520));
                    frame.Arrange(new Rect(0, 0, 520, 520));
                    frame.UpdateLayout();
                    var bitmap = new RenderTargetBitmap(520, 520, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(frame);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(folder, $"doctor-{code}.png"));
                    png.Save(file);
                });
            }
        }
        finally
        {
            Sta.Run(() => UiText.Current.SetLanguage(Dockhaven.Models.AppLanguage.English));
        }
    }
}
