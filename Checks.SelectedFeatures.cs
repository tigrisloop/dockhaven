using System.IO;
using System.Text;
using System.Windows;
using Dockhaven.Services;
using Dockhaven.Services.Notifications;

namespace Dockhaven;

internal static partial class Checks
{
    private static void CheckSelectedFeatures(TextWriter log)
    {
        var work = new Int32Rect(-1200, 20, 1200, 880);
        var fit = WindowPlacement.Fit(new(1800, -40, 1700, 650), work, false);
        if (fit != new Int32Rect(-1200, 20, 1200, 650))
            throw new InvalidOperationException("Window recovery did not clamp a removed monitor rectangle.");
        var center = WindowPlacement.Fit(new(1800, -40, 600, 400), work, true);
        if (center != new Int32Rect(-900, 260, 600, 400))
            throw new InvalidOperationException("Centering on a negative-coordinate display failed.");
        log.WriteLine("PASS window restore and placement constrained to a secondary display.");
        var displays = Displays.Read();
        if (displays.Select(display => display.Key).Distinct().Count() != displays.Length)
            throw new InvalidOperationException("Monitor preferences did not resolve to a unique key for each active display.");
        log.WriteLine($"PASS distinct monitor keys for {displays.Length} active display(s).");

        var note = NotificationFeed.Parse(1, "test", DateTime.UtcNow.ToFileTimeUtc(),
            Encoding.UTF8.GetBytes("""<toast><visual><binding><text>Message</text></binding></visual><actions><input id="reply" type="text"/><action content="Reply" hint-inputId="reply"/></actions></toast>"""));
        if (note?.Title != "Message") throw new InvalidOperationException("Notification with reply controls lost its message.");
        log.WriteLine("PASS notification parser retained the message when native reply controls were present.");
    }
}
