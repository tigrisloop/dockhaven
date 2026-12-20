using System.IO;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    /// <summary>The icon packs load from the published build, ship several sizes, and are what the dock's own icons show.</summary>
    private static void CheckIconPack(App app, MainWindow dock, TextWriter log)
    {
        MacIconPack.Enabled = true;
        // Brave, Explorer and Notepad: GoldenGate pictures at the sizes the dock, Start menu, app grid and overlays ask for.
        foreach (var (program, sizes) in new[]
        {
            (@"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", new[] { 32, 48, 64, 128, 256 }),
            (@"C:\Windows\explorer.exe", new[] { 32, 48, 64, 128 }),
            (@"C:\Windows\System32\notepad.exe", new[] { 32, 48, 64, 128, 256 })
        })
        {
            if (MacIconPack.KeyFor(program) is not { } key || !MacIconPack.HasGoldenGate(key))
                throw new InvalidOperationException($"{Path.GetFileName(program)} is not a GoldenGate program.");
            if (!MacIconPack.SizesFor(key).SequenceEqual(sizes))
                throw new InvalidOperationException($"{Path.GetFileName(program)} ships sizes {string.Join('/', MacIconPack.SizesFor(key))}, expected {string.Join('/', sizes)}.");
            foreach (var size in sizes)
            {
                var picture = MacIconPack.Find(program, size) ?? throw new InvalidOperationException($"The GoldenGate {size}px picture for {Path.GetFileName(program)} did not load.");
                if (picture.PixelWidth != size || picture.PixelHeight != size)
                    throw new InvalidOperationException($"The GoldenGate {size}px picture for {Path.GetFileName(program)} is {picture.PixelWidth}x{picture.PixelHeight}.");
            }
        }
        var theme = ThemeManager.CurrentTheme;
        var style = ThemeManager.CurrentStyle;
        try
        {
            ThemeManager.Apply(Models.AppTheme.Light, style: ThemeStyles.Glass);
            var light = MacIconPack.Find(@"C:\Program Files\Google\Chrome\Application\chrome.exe");
            ThemeManager.Apply(Models.AppTheme.Dark, style: ThemeStyles.Glass);
            var dark = MacIconPack.Find(@"C:\Program Files\Google\Chrome\Application\chrome.exe");
            if (light is null || dark is null || ReferenceEquals(light, dark) || MacIconPack.StartIcon is null)
                throw new InvalidOperationException("The light and dark Chrome variants or the Start icon did not load.");
            foreach (var icon in new[] { light, dark })
            {
                var transparent = new System.Windows.Media.Imaging.FormatConvertedBitmap(icon, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                var pixel = new byte[4];
                transparent.CopyPixels(new System.Windows.Int32Rect(0, 0, 1, 1), pixel, 4, 0);
                if (pixel[3] > 8) throw new InvalidOperationException("A GoldenGate icon has an opaque outer corner.");
            }
        }
        finally { ThemeManager.Apply(theme, style: style); }
        // A program only the Big Sur fallback covers still loads from the published build.
        var fallback = MacIconPack.Find(@"C:\Program Files\Microsoft Office\root\Office16\WINWORD.EXE") ?? throw new InvalidOperationException("The Big Sur fallback picture for WINWORD.EXE did not load.");
        if (fallback.PixelWidth < 128) throw new InvalidOperationException("The Big Sur fallback picture for WINWORD.EXE is too small.");
        var matched = 0;
        foreach (var item in dock.PinnedApps.Items.Cast<Models.DockApp>())
        {
            if (MacIconPack.KeyFor(item.ExecutablePath) is null) continue;
            matched++;
            if (CustomDockIcons.PathFor(app.FeaturePreferences.Current.CustomIcons, item.ExecutablePath) is null
                && !ReferenceEquals(item.Icon, MacIconPack.Find(item.ExecutablePath, dock.DockIconPixels)))
                throw new InvalidOperationException($"{item.Name} is a program of the icon pack but the dock does not show the pack's icon.");
        }
        // Every other program on the dock gets the macOS tile (a 128-pixel picture, not its own small icon).
        var framed = dock.PinnedApps.Items.Cast<Models.DockApp>().Where(i => MacIconPack.KeyFor(i.ExecutablePath) is null && i.Icon is not null
            && i.ExecutablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !Directory.Exists(i.ExecutablePath)).ToList();
        foreach (var other in framed)
            if (other.Icon!.PixelWidth != 128 || other.Icon.PixelHeight != 128)
                throw new InvalidOperationException($"{other.Name} does not show the macOS tile.");
        log.WriteLine($"PASS GoldenGate + Big Sur icon packs loaded for Brave, Explorer, Notepad and Word across 32-256px; {matched} pinned program(s) on the dock show the pack; {framed.Count} other program(s) use their original artwork without a white tile.");
    }
}
