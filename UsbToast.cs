using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>The frosted top-right card shown when a USB drive, phone or headset is plugged in. Shows at most two at once.</summary>
internal sealed class UsbToast : Window
{
    private const double CardWidth = 340;
    private const double Gap = 8;
    private static readonly List<UsbToast> Open = [];
    private static readonly TimeSpan Linger = TimeSpan.FromSeconds(8);

    private readonly UsbArrival _arrival;
    private readonly DispatcherTimer _timer = new() { Interval = Linger };
    private readonly TextBlock _detail;
    private readonly WrapPanel _buttons = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly Border _sheet;
    private CancellationTokenSource? _lookup;
    private readonly string _kind;
    private bool _closed, _looking;

    /// <summary>Starts listening; <paramref name="enabled"/> reads the notification-banner setting at arrival time.</summary>
    internal static void Attach(Func<bool> enabled)
    {
        UsbDeviceWatcher.Arrived += arrival =>
        {
            if (!enabled() || NotificationBanner.IsFullScreenAppInFront()) return;
            Show(arrival);
        };
    }

    internal static int OpenCount => Open.Count;

    internal static void Show(UsbArrival arrival)
    {
        while (Open.Count >= 2) Open[0].Dismiss();
        var toast = new UsbToast(arrival);
        Open.Add(toast);
        toast.Appear();
        Restack();
        toast.BeginLookup();
    }

    private static void Restack()
    {
        var area = SystemParameters.WorkArea;
        var top = area.Top + 10;
        foreach (var toast in Open.AsEnumerable().Reverse())
        {
            toast.Left = area.Right - CardWidth - 16;
            toast.Top = top;
            top += toast.ActualHeight + Gap;
        }
    }

    private UsbToast(UsbArrival arrival)
    {
        _arrival = arrival;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        GpuTransparency.Prepare(this);
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = CardWidth;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "Dockhaven USB";
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        UseLayoutRounding = true;

        var kind = arrival.Kind switch
        {
            UsbKind.Storage => UiText.Get("UsbToastStorage"),
            UsbKind.Phone => UiText.Get("UsbToastPhone"),
            _ => UiText.Get("UsbToastAudio")
        };
        var name = new TextBlock { Text = arrival.Name, FontWeight = FontWeights.SemiBold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        _kind = kind;
        _detail = new TextBlock { Text = arrival.Kind == UsbKind.Storage ? kind + "  ·  " + UiText.Get("UsbToastPreparing") : kind, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
        _detail.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        var stack = new StackPanel();
        stack.Children.Add(name);
        stack.Children.Add(_detail);
        stack.Children.Add(_buttons);
        if (arrival.Kind != UsbKind.Storage)
            AddButton(UiText.Get("UsbToastSettings"), () => { Launch("ms-settings:connecteddevices"); Dismiss(); });
        AddButton(UiText.Get("UsbToastDismiss"), Dismiss);
        _sheet = new Border { Child = stack, Padding = new Thickness(12, 10, 14, 11), CornerRadius = new CornerRadius(16), Background = Brushes.Transparent };
        Content = _sheet;
        System.Windows.Automation.AutomationProperties.SetName(this, $"{kind}: {arrival.Name}");

        _timer.Tick += (_, _) => { if (!IsMouseOver) Dismiss(); };
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => RestartTimer();
        // A removed drive takes its toast away, so Open and Eject never act on a stale disk.
        EventHandler gone = (_, _) =>
        {
            if (_arrival.Kind != UsbKind.Storage || _looking || _closed) return;
            var id = _arrival.PnpId;
            _ = Task.Run(() => DriveLetters(id).Count == 0 && !CanEject(id)).ContinueWith(done =>
            {
                if (done.IsCompletedSuccessfully && done.Result) Dispatcher.BeginInvoke(Dismiss);
            });
        };
        UsbStorage.CountChanged += gone;
        Closed += (_, _) => { _closed = true; _timer.Stop(); Open.Remove(this); _lookup?.Cancel(); UsbStorage.CountChanged -= gone; };
    }

    private void AddButton(string text, Action click)
    {
        var button = new Button { Content = text, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        button.SetResourceReference(StyleProperty, "WidgetPillButton");
        button.Click += (_, _) => click();
        _buttons.Children.Add(button);
    }

    private void RestartTimer()
    {
        _timer.Stop();
        if (!_closed) _timer.Start();
    }

    private void Appear()
    {
        Left = SystemParameters.WorkArea.Right - CardWidth - 16;
        Top = -4000;
        Show();
        UpdateLayout();
        var tint = TryFindResource("PanelFrostTint") is Color color ? color : Color.FromArgb(0xC8, 0x19, 0x1A, 0x1F);
        if (!GpuTransparency.Frost(this, tint))
        {
            _sheet.SetResourceReference(Border.BackgroundProperty, "WidgetPopupFill");
            _sheet.SetResourceReference(Border.BorderBrushProperty, "DockBorderMaterial");
            _sheet.BorderThickness = new Thickness(1);
        }
        // The countdown starts after the drive letter lookup, so the toast cannot vanish while it still says Preparing.
        if (_arrival.Kind != UsbKind.Storage) _timer.Start();
    }

    private void Dismiss()
    {
        if (_closed) return;
        _closed = true;
        _timer.Stop();
        _lookup?.Cancel();
        Open.Remove(this);
        Close();
        Restack();
    }

    // ---- Storage: find the drive letter, then offer Open and Safely eject ----

    private void BeginLookup()
    {
        if (_arrival.Kind != UsbKind.Storage) return;
        var cts = _lookup = new CancellationTokenSource();
        var dispatcher = Dispatcher;
        _looking = true;
        _ = Task.Run(async () =>
        {
            try
            {
                for (var attempt = 0; attempt < 20 && !cts.IsCancellationRequested; attempt++)
                {
                    var letters = DriveLetters(_arrival.PnpId);
                    if (letters.Count > 0)
                    {
                        var eject = CanEject(_arrival.PnpId);
                        _ = dispatcher.BeginInvoke(() => LettersFound(letters, eject));
                        return;
                    }
                    await Task.Delay(500, CancellationToken.None);
                }
            }
            catch (Exception ex)
            {
                // Whatever went wrong, fall through to the name-only card below so it can still close itself.
                AppLog.Write($"USB toast lookup: {ex.Message}");
            }
            // No letter in ten seconds: show the name only.
            _ = dispatcher.BeginInvoke(() =>
            {
                if (_closed) return;
                _looking = false;
                _detail.Text = _kind;
                RestartTimer();
            });
        }, cts.Token);
    }

    private void LettersFound(List<string> letters, bool canEject)
    {
        if (_closed) return;
        _looking = false;
        var letter = letters[0];
        try
        {
            var info = new DriveInfo(letter);
            _detail.Text = $"{letter}  ·  {string.Format(UiText.Get("UsbToastFree"), FormatSize(info.AvailableFreeSpace))}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _detail.Text = letter; }
        _buttons.Children.Clear();
        Dispatcher.BeginInvoke(Restack, DispatcherPriority.Loaded); // the card may grow when buttons wrap
        // Several volumes: one Open button per drive letter.
        foreach (var each in letters)
            AddButton(letters.Count > 1 ? $"{UiText.Get("UsbToastOpen")} {each}" : UiText.Get("UsbToastOpen"), () => OpenIfStillThere(each));
        if (canEject) AddButton(UiText.Get("UsbToastEject"), EjectNow);
        AddButton(UiText.Get("UsbToastDismiss"), Dismiss);
        RestartTimer();
    }

    /// <summary>Opens the drive only while the same physical disk is still connected.</summary>
    private void OpenIfStillThere(string letter)
    {
        var id = _arrival.PnpId;
        _ = Task.Run(() => DriveLetters(id).Contains(letter, StringComparer.OrdinalIgnoreCase)).ContinueWith(done => Dispatcher.BeginInvoke(() =>
        {
            if (done.IsCompletedSuccessfully && done.Result) { Launch(letter + "\\"); Dismiss(); }
            else Dismiss(); // the device was removed or the letter changed
        }));
    }

    private void EjectNow()
    {
        var id = _arrival.PnpId;
        _ = Task.Run(() =>
        {
            try
            {
                var drive = UsbStorage.Read().FirstOrDefault(d => string.Equals(d.InstanceId, id, StringComparison.OrdinalIgnoreCase));
                return drive is not null && UsbStorage.Eject(drive);
            }
            catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException) { return false; }
        }).ContinueWith(done => Dispatcher.BeginInvoke(() =>
        {
            if (done.IsCompletedSuccessfully && done.Result) Dismiss();
            else { _detail.Text = UiText.Get("UsbToastBusy"); RestartTimer(); }
        }));
    }

    private static bool CanEject(string pnpId)
    {
        try { return UsbStorage.Read().Any(d => string.Equals(d.InstanceId, pnpId, StringComparison.OrdinalIgnoreCase)); }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The mounted drive letters of the physical disk with this PNP id (none until Windows has mounted a volume).</summary>
    private static List<string> DriveLetters(string pnpId)
    {
        var letters = new List<string>();
        try
        {
            var escaped = pnpId.Replace("\\", "\\\\").Replace("'", "\\'");
            using var disks = new ManagementObjectSearcher($"SELECT DeviceID FROM Win32_DiskDrive WHERE PNPDeviceID = '{escaped}'");
            foreach (ManagementObject disk in disks.Get())
            {
                using (disk)
                {
                    foreach (ManagementObject partition in disk.GetRelated("Win32_DiskPartition"))
                    {
                        using (partition)
                        {
                            foreach (ManagementObject logical in partition.GetRelated("Win32_LogicalDisk"))
                            {
                                using (logical)
                                    if (logical["DeviceID"] is string letter) letters.Add(letter);
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            AppLog.Write($"USB drive letter lookup: {ex.Message}");
        }
        return letters;
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 40 => $"{bytes / (double)(1L << 40):0.#} TB",
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.#} GB",
        _ => $"{bytes / (double)(1L << 20):0} MB"
    };

    private static void Launch(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        { AppLog.Write($"USB toast could not open {target}: {ex.Message}"); }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is not HwndSource source) return;
        GpuTransparency.Apply(this);
        // Tool window that never activates, so the toast cannot steal focus from the user's app.
        var style = GetWindowLongPtr(source.Handle, -20).ToInt64();
        SetWindowLongPtr(source.Handle, -20, new nint((style | 0x00000080 | 0x08000000) & ~0x00040000));
        source.AddHook((nint _, int message, nint _, nint _, ref bool handled) =>
        {
            if (message != 0x0021) return 0;
            handled = true;
            return 3;
        });
    }
}
