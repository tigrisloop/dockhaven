using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation.Peers;
using Dockhaven.Services;
using static Dockhaven.Services.WindowsStartKey;

namespace Dockhaven;

internal static partial class Checks
{
    private static async Task CheckWindowsStartKey(App app, TextWriter log)
    {
        (app.FeatureDock ?? throw new InvalidOperationException("The full dock did not start.")).Activate();
        using var binding = app.BindStartKey();
        foreach (var key in new[] { Left, Right })
        {
            Press(Key(key, Extended, test: true), Key(key, Extended | KeyUp, test: true));
            for (var i = 0; i < 20 && !app.Windows.OfType<StartMenuWindow>().Any(); i++) await Task.Delay(50);
            var menu = app.Windows.OfType<StartMenuWindow>().Single();
            if (StartKeyForeground() != Displays.Handle(menu))
                throw new InvalidOperationException("Dockhaven Start did not receive focus after the Windows key.");
            if (key == Left)
            {
                menu.Search.Text = "Control Panel";
                Press(Key(0x28, Extended, test: true), Key(0x28, Extended | KeyUp, test: true));
                // The key is processed on the dispatcher; the dock may be busy for a moment, so wait for the live region to change.
                StartMenuWindow.Entry? result = null;
                string? announced = null;
                for (var i = 0; i < 60; i++)
                {
                    await Task.Delay(50);
                    result = menu.Results.SelectedItem as StartMenuWindow.Entry;
                    announced = UIElementAutomationPeer.FromElement(menu.ResultAnnouncement)?.GetName();
                    if (result is not null && announced == result.Name) break;
                }
                if (!menu.Search.IsKeyboardFocused || result is null || announced != result.Name)
                    throw new InvalidOperationException(
                        $"Start did not expose the arrow-selected result through its live region (selected={result?.Name ?? "none"}, announced={announced ?? "none"}, search focused={menu.Search.IsKeyboardFocused}).");
                log.WriteLine("PASS Start exposed the arrow-selected result through UI Automation while keeping search focused.");
            }
            Press(Key(key, Extended, test: true), Key(key, Extended | KeyUp, test: true));
            for (var i = 0; i < 20 && menu.IsVisible; i++) await Task.Delay(50);
            if (menu.IsVisible) throw new InvalidOperationException("A second Windows key tap did not close Dockhaven Start.");
        }
        Press(Key(Left, Extended, test: true), Key(0x52, test: true),
              Key(0x52, KeyUp, test: true), Key(Left, Extended | KeyUp, test: true));
        var name = new StringBuilder(64);
        for (var i = 0; i < 20; i++)
        {
            GetClassNameW(StartKeyForeground(), name, name.Capacity);
            if (name.ToString() == "#32770") break;
            await Task.Delay(50);
        }
        if (name.ToString() != "#32770" || app.Windows.OfType<StartMenuWindow>().Any())
            throw new InvalidOperationException("Win+R did not open the Windows Run dialog.");
        Press(Key(0x1B, test: true), Key(0x1B, KeyUp, test: true));
        log.WriteLine("PASS Left and right Windows keys opened and closed Dockhaven Start; Win+R still opened the Windows Run dialog.");

        static void Press(params Input[] keys)
        {
            if (Send(keys) != keys.Length) throw new InvalidOperationException("Could not send Windows key test input.");
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static extern nint StartKeyForeground();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassNameW(nint window, StringBuilder name, int size);
}
