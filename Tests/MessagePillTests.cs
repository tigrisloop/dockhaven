using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

/// <summary>
/// The messages while the full dock is not there (the compact dock). The pill is made cloaked: nobody sees it. The full dock itself
/// is not built here; it takes the handler the way the second test does.
/// </summary>
[Collection("UiText")]
public class MessagePillTests
{
    [Fact]
    public void WithTheCompactDockAMessageShowsInThePillAlsoAfterTheFullDock() => OnCompact(app =>
    {
        app.SyncFeatureDock(); // the start with the compact dock
        Assert.Null(app.MessagePill); // made for a message, not before

        Ui.ShowHud("IconPin", "first");
        var pill = app.MessagePill;
        Assert.NotNull(pill);
        Assert.True(pill.IsVisible);
        Ui.ShowHud("IconPin", "second");
        Assert.Same(pill, app.MessagePill);

        var full = new List<string>();
        Ui.HudHandler = (_, text) => full.Add(text); // the full dock was open and has closed: its handler is still there
        app.SyncFeatureDock();
        Ui.ShowHud("IconPin", "third");
        Assert.Empty(full);
        Assert.NotNull(app.MessagePill);
    });

    [Fact]
    public void TheFullDockTakesTheMessagesAndThePillLeavesNoWindowBehind() => OnCompact(app =>
    {
        app.SyncFeatureDock();
        Ui.ShowHud("IconPin", "note");
        var closed = false;
        app.MessagePill!.Closed += (_, _) => closed = true;

        var full = new List<string>();
        Ui.HudHandler = (_, text) => full.Add(text); // what the full dock does when it opens
        Ui.ShowHud("IconPin", "for the dock");
        Assert.Equal(["for the dock"], full);

        PumpUntil(() => closed);
        Assert.True(closed);
        Assert.Null(app.MessagePill);
    });

    [Fact]
    public void InArabicThePillReadsRightToLeft() => OnCompact(app =>
    {
        app.SyncFeatureDock();
        var language = UiText.Current.Language;
        try
        {
            UiText.Current.SetLanguage(AppLanguage.Arabic);
            Ui.ShowHud("IconPin", "note");
            var surface = (FrameworkElement)app.MessagePill!.Content;
            Assert.Equal(FlowDirection.RightToLeft, surface.FlowDirection);
            UiText.Current.SetLanguage(AppLanguage.English);
            Assert.Equal(FlowDirection.LeftToRight, surface.FlowDirection);
        }
        finally { UiText.Current.SetLanguage(language); }
    });

    [Fact]
    public void TheMessageAfterAMoveIsShownOnce() => OnCompact(app =>
    {
        app.SyncFeatureDock();
        var boxes = new List<string>();

        app.TellMoved("moved", boxes.Add);

        Assert.Equal(["moved"], boxes); // the compact dock says it in a box, as before, and not in the pill as well
        Assert.Null(app.MessagePill);
    });

    private static void OnCompact(Action<App> body)
    {
        var app = TestApplication.Ensure();
        Sta.Run(() =>
        {
            var (handler, advanced) = (Ui.HudHandler, app.Prefs.AdvancedDock);
            app.Prefs.AdvancedDock = false;
            app.PillMade = pill => Cloak(new WindowInteropHelper(pill).EnsureHandle());
            try
            {
                Ui.HudHandler = null;
                body(app);
            }
            finally
            {
                app.MessagePill?.Close();
                app.PillMade = null;
                (Ui.HudHandler, app.Prefs.AdvancedDock) = (handler, advanced);
            }
        });
    }

    private static void PumpUntil(Func<bool> done)
    {
        var until = Environment.TickCount64 + 30_000;
        while (!done() && Environment.TickCount64 < until)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }

    private static void Cloak(nint window)
    {
        var on = 1;
        Assert.Equal(0, DwmSetWindowAttribute(window, 13 /* DWMWA_CLOAK */, ref on, sizeof(int)));
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
