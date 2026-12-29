using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Dockhaven.DesktopWidgets;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public sealed class CountdownWidgetTests
{
    private sealed class Host(DeskItem item) : IDeskHost
    {
        public DeskItem Item => item;
        public bool IsLive => true;
        public void Save() { }
        public void Rebuild() { }
        public void FocusInput(IInputElement element) { }
    }

    private static object? Call(object target, string method, params object?[] args) =>
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);

    private static DeskWidget DeskTimer(DeskItem item)
    {
        var widget = DeskCatalog.Find("timer")!.Create();
        typeof(DeskWidget).GetProperty(nameof(DeskWidget.Host))!.SetValue(widget, new Host(item));
        widget.Build();
        return widget;
    }

    private static void Run(Action body) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        try { body(); }
        finally
        {
            foreach (var countdown in Countdowns.All) countdown.Reset();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    /// <summary>A widget left listening would fail whichever test changes the language next, on a thread that is not its own.</summary>
    [Fact]
    public void ADisposedCountdownWidgetNoLongerFollowsTheLanguage()
    {
        Run(() => new Widgets.StopwatchWidget().Dispose());
        var before = UiText.Current.Language;
        try { UiText.Current.SetLanguage(before == Models.AppLanguage.Arabic ? Models.AppLanguage.English : Models.AppLanguage.Arabic); }
        finally { UiText.Current.SetLanguage(before); }
    }

    [Fact]
    public void ADesktopTimerKeepsRunningWhenItsWindowClosesAndStopsWhenItIsTakenOff() => Run(() =>
    {
        var item = new DeskItem { Kind = "timer", Size = DeskSize.Strip };
        var widget = DeskTimer(item);
        Assert.Empty(Countdowns.All);

        Call(widget, "Toggle");
        var countdown = Assert.Single(Countdowns.All);
        Assert.Equal(TimeSpan.FromMinutes(5), countdown.Length);

        widget.Dispose(); // Windows dropped the window; it is opened again
        var again = DeskTimer(item);
        again.Tick();
        Assert.Same(countdown, Assert.Single(Countdowns.All));
        Assert.True(countdown.Running);

        again.Removed();
        Assert.Empty(Countdowns.All);
    });

    [Fact]
    public void TheDockCountdownIsStillThereForANewWidgetAndOneStopwatchLeavesItBehind() => Run(() =>
    {
        var widget = new Widgets.StopwatchWidget();
        Call(widget, "Choose", (TimeSpan?)TimeSpan.FromMinutes(10));
        var countdown = Assert.Single(Countdowns.All);
        widget.Dispose();

        var next = new Widgets.StopwatchWidget();
        Call(next, "StartPause");
        Assert.False(countdown.Running);
        Assert.Same(countdown, Assert.Single(Countdowns.All));

        Call(next, "Choose", new object?[] { null });
        Assert.Empty(Countdowns.All);
        next.Dispose();
    });
}
