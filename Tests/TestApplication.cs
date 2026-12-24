using System.Windows;

namespace Dockhaven.Tests;

/// <summary>
/// One WPF Application for the whole test run (Windows allows one per process). Tests that need the app's styles ask for it here, so
/// none of them depends on another test having created it first (the order tests run in is not fixed).
/// </summary>
internal static class TestApplication
{
    private static readonly object Gate = new();

    /// <summary>
    /// The application, created (with its resources) by the first caller. It gets a thread of its own that never handles messages:
    /// a new Application queues its start-up there, and a test that pumped that thread would start a real dock.
    /// </summary>
    internal static App Ensure()
    {
        lock (Gate)
        {
            if (Application.Current is App existing) return existing;
            App app = null!;
            Sta.Run(() =>
            {
                app = new App();
                app.InitializeComponent();
            });
            return app;
        }
    }
}
