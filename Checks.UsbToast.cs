using System.IO;
using System.Windows;
using Dockhaven.Services;

namespace Dockhaven;

internal static partial class Checks
{
    private static async Task CheckUsbToast(TextWriter log)
    {
        UsbToast.Show(new UsbArrival(UsbKind.Phone, "Check phone", "USB\\VID_TEST&PID_1\\A"));
        UsbToast.Show(new UsbArrival(UsbKind.Audio, "Check headset", "USB\\VID_TEST&PID_2\\B"));
        UsbToast.Show(new UsbArrival(UsbKind.Phone, "Check phone 2", "USB\\VID_TEST&PID_3\\C"));
        if (UsbToast.OpenCount != 2) throw new InvalidOperationException($"Expected two USB toasts at most, found {UsbToast.OpenCount}.");
        var cards = Application.Current.Windows.OfType<Window>().Where(w => w.Title == "Dockhaven USB").ToList();
        if (cards.Count != 2 || cards.Any(c =>
        {
            var handle = Displays.Handle(c);
            var box = Displays.Bounds(handle);
            return !Displays.TryGetAreas(Displays.MonitorFromWindow(handle, 2), out _, out var area) ||
                box.X < area.X || box.Y < area.Y || box.X + box.Width > area.X + area.Width || box.Y + box.Height > area.Y + area.Height;
        }))
            throw new InvalidOperationException("USB toasts did not sit inside the top-right of the work area.");
        foreach (var card in cards) card.Close();
        await Task.Delay(50);
        log.WriteLine("PASS USB toast showed at most two cards inside the top-right of the work area.");
    }
}
