using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace Dockhaven.Services.Notifications;

/// <summary>Foxmail 7.2 displays its own new-mail window instead of a Windows toast.</summary>
internal sealed class FoxmailAlerts : IDisposable
{
    internal static FoxmailAlerts Shared { get; } = new();
    private IDisposable? _shown;
    private long _lastAlert = -1000;

    private FoxmailAlerts() { }

    internal event Action<string>? Arrived;

    internal void Start() => _shown ??= WindowEvents.Shared.Listen(WindowEvents.Show, WindowEvents.Show, OnWindowShown);

    public void Dispose()
    {
        _shown?.Dispose();
        _shown = null;
    }

    private void OnWindowShown(WindowEvent shown)
    {
        var window = shown.Window;
        var name = new StringBuilder(64);
        if (GetClassName(window, name, name.Capacity) == 0 || name.ToString() != "TNewMailNotifier.UnicodeClass") return;
        GetWindowThreadProcessId(window, out var pid);
        try
        {
            using var process = Process.GetProcessById((int)pid);
            if (!string.Equals(process.ProcessName, "Foxmail", StringComparison.OrdinalIgnoreCase)
                || process.MainModule?.FileName is not { } path) return;
            var now = Environment.TickCount64;
            if (now - _lastAlert < 500) return;
            _lastAlert = now;
            System.Windows.Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (_shown is not null) Arrived?.Invoke(path);
            });
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // The popup can disappear while the app is being closed.
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int size);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
}
