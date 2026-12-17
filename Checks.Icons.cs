using System.IO;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    /// <summary>The macOS Big Sur pack loads from the published build and is what the dock's own icons show.</summary>
    private static void CheckIconPack(App app, MainWindow dock, TextWriter log)
    {
        MacIconPack.Enabled = true;
        foreach (var program in new[] { @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", @"C:\Windows\explorer.exe", @"C:\Windows\System32\notepad.exe" })
        {
            var picture = MacIconPack.Find(program) ?? throw new InvalidOperationException($"The icon pack picture for {Path.GetFileName(program)} did not load.");
            if (picture.PixelWidth < 64) throw new InvalidOperationException($"The icon pack picture for {Path.GetFileName(program)} is too small.");
        }
        var matched = 0;
        foreach (var item in dock.PinnedApps.Items.Cast<Models.DockApp>())
        {
            if (MacIconPack.KeyFor(item.ExecutablePath) is null) continue;
            matched++;
            if (!ReferenceEquals(item.Icon, MacIconPack.Find(item.ExecutablePath)))
                throw new InvalidOperationException($"{item.Name} is a program of the icon pack but the dock does not show the pack's icon.");
        }
        // Every other program on the dock gets the macOS tile (a 128-pixel picture, not its own small icon).
        var framed = dock.PinnedApps.Items.Cast<Models.DockApp>().Where(i => MacIconPack.KeyFor(i.ExecutablePath) is null && i.Icon is not null
            && i.ExecutablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !Directory.Exists(i.ExecutablePath)).ToList();
        foreach (var other in framed)
            if (other.Icon!.PixelWidth != 128 || other.Icon.PixelHeight != 128)
                throw new InvalidOperationException($"{other.Name} does not show the macOS tile.");
        log.WriteLine($"PASS macOS Big Sur icon pack loaded for Brave, Explorer and Notepad; {matched} pinned program(s) on the dock show it; {framed.Count} other program(s) wear the macOS tile.");
    }
}
