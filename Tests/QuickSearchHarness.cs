using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>A Quick Search window that is built and filled but never shown, on its own thread with its own message loop.</summary>
internal static class QuickSearchHarness
{
    internal static void Run(Action<QuickSearchWindow> body)
    {
        // WPF queues App.OnStartup on the thread that creates the Application, and this harness runs a message loop. So the app is
        // made on a thread that ends at once: its queue never runs, and no test can start a real dock.
        Sta.Run(() => TestApplication.Ensure());
        Sta.Run(() => RunOnOwnThread(body));
    }

    private static void RunOnOwnThread(Action<QuickSearchWindow> body)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        var language = UiText.Current.Language;
        UiText.Current.SetLanguage(AppLanguage.English);
        var dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        try
        {
            var window = (QuickSearchWindow)Activator.CreateInstance(typeof(QuickSearchWindow), nonPublic: true)!;
            // The window's own reads of this PC's apps and files are dropped, so fake lists stay; keys still work.
            Field<CancellationTokenSource>(window, "_indexing").Cancel();
            Set(window, "_indexing", new CancellationTokenSource());
            Set(window, "_windows", null);           // nor is the Windows index of this PC ever asked
            Set(window, "_everything", null);        // nor an Everything that runs on it
            Set(window, "_ownIndex", null);          // nor Dockhaven's own list of names
            body(window);
        }
        finally
        {
            UiText.Current.SetLanguage(language);
            dispatcher.InvokeShutdown();
        }
    }

    /// <summary>Runs the message loop until <paramref name="done"/>, and fails after five seconds.</summary>
    internal static void Pump(Func<bool> done)
    {
        Assert.NotSame(Application.Current.Dispatcher, Dispatcher.CurrentDispatcher);   // never the loop that would start the app
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), "Quick Search did not get there in five seconds.");
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
    }

    internal static TextBox Box(QuickSearchWindow window) => Field<TextBox>(window, "_box");

    internal static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;

    internal static void Set(object owner, string name, object? value) =>
        owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(owner, value);
}
