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
        var area = SystemParameters.WorkArea;
        if (cards.Count != 2 || cards.Any(c => c.Left + c.ActualWidth > area.Right + 1 || c.Top < area.Top - 1))
            throw new InvalidOperationException("USB toasts did not sit inside the top-right of the work area.");
        foreach (var card in cards) card.Close();
        await Task.Delay(50);
        log.WriteLine("PASS USB toast showed at most two cards inside the top-right of the work area.");
    }
}
