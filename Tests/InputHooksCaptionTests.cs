using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The compact dock's watch for the Minimize button, on made-up events far off every screen.</summary>
public class InputHooksCaptionTests
{
    [Fact]
    public void ItListensOnlyWhileOn_NeverSwallows_AndLooksAtTheWindowOutsideTheHook() => Sta.Run(() =>
    {
        using var system = new FakeHooks();
        var dispatcher = Dispatcher.CurrentDispatcher;
        var queued = 0;
        dispatcher.Hooks.OperationPosted += (_, _) => queued++;
        using var genie = new GenieAnimator();
        using var caption = new CaptionGenie(genie, dispatcher, static _ => null, system.Host);
        Assert.Equal(0, system.Installs);

        caption.SetEnabled(true);
        caption.SetEnabled(true);
        Assert.True(system.Has(FakeHooks.Mouse));
        Assert.False(system.Has(FakeHooks.Keyboard));

        queued = 0;
        Assert.False(system.Point(0x201, -30000, -30000));
        Assert.False(system.Point(0x202, -30000, -30000));
        Assert.Equal(2, queued); // the press and the release; the window under the pointer is read later
        dispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);

        caption.SetEnabled(false);
        Assert.False(system.Has(FakeHooks.Mouse));
        Assert.Throws<InvalidOperationException>(() => caption.CheckPress(0, 0, 0));
        caption.SetEnabled(true);
        Assert.True(system.Has(FakeHooks.Mouse));
    });
}
