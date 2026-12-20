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
    private bool _closed, _looking, _actionPending;
    private Display _display;

    /// <summary>Starts listening; <paramref name="enabled"/> reads the notification-banner setting at arrival time.</summary>
    internal static void Attach(Func<bool> enabled)
    {
        UsbDeviceWatcher.StorageRemoved += id =>
        {
            foreach (var toast in Open.Where(t => t._arrival.Kind == UsbKind.Storage &&
                     t._arrival.PnpId.Equals(id, StringComparison.OrdinalIgnoreCase)).ToArray()) toast.Dismiss();
        };
        UsbDeviceWatcher.Arrived += arrival =>
        {
            if (!enabled() || NotificationBanner.IsFullScreenAppInFront()) return;
            Show(arrival);
        };
    }

    internal static int OpenCount => Open.Count;

    internal static void Show(UsbArrival arrival)
    {
        if (Open.Any(t => UsbDeviceWatcher.IsSameDevice(t._arrival, arrival))) return;
        while (Open.Count >= 2)
        {
            var oldest = Open[0];
            oldest.Dismiss();
            // Closed removes it, but not if it was already closing; take it out here so this cannot spin.
            Open.Remove(oldest);
        }
        var displays = Displays.Read();
        var monitor = Displays.MonitorFromWindow(GetForegroundWindow(), 2);
        var display = displays.FirstOrDefault(d => d.Handle == monitor);
        if (display.Handle == 0) display = displays.FirstOrDefault();
        var toast = new UsbToast(arrival) { _display = display };
        if (Open.Count == 0) Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
        Open.Add(toast);
        toast.Appear();
        Restack();
        toast.BeginLookup();
    }

    private static void DisplayChanged(object? sender, EventArgs e) =>
        Application.Current?.Dispatcher.BeginInvoke(Restack, DispatcherPriority.Loaded);

    private static void Restack()
    {
        if (Open.Count == 0) return;
        var displays = Displays.Read();
        var obstacles = Application.Current.Windows.OfType<Window>()
            .Where(w => w.IsVisible && w is DockWindow or MainWindow or TopBarWindow)
            .Select(w => Displays.Bounds(Displays.Handle(w))).Where(rect => !rect.IsEmpty).ToList();
        foreach (var toast in Open.AsEnumerable().Reverse())
        {
            if (!Displays.TryGetAreas(toast._display.Handle, out _, out var work))
            {
                toast._display = displays.FirstOrDefault();
                work = toast._display.Work;
            }
            if (work.Width <= 0 || work.Height <= 0) continue;
            var handle = Displays.Handle(toast);
            var scale = Math.Max(1, Displays.MonitorDpi(toast._display, handle)) / 96d;
            var card = CardBounds(work, scale, toast.ActualHeight, obstacles);
            if (Displays.Bounds(handle) != card) Displays.Move(handle, card);
            obstacles.Add(card);
        }
    }

    internal static Int32Rect CardBounds(Int32Rect work, double scale, double heightDip, IReadOnlyList<Int32Rect> obstacles)
    {
        var margin = Math.Min((int)Math.Round(16 * scale), Math.Max(0, work.Width - 1));
        var inset = Math.Min((int)Math.Round(10 * scale), Math.Max(0, work.Height - 1));
        var gap = (int)Math.Round(Gap * scale);
        var width = Math.Clamp((int)Math.Round(CardWidth * scale), 1, work.Width - margin);
        var height = Math.Clamp((int)Math.Ceiling(heightDip * scale), 1, work.Height - inset);
        var right = work.X + work.Width;
        var bottom = work.Y + work.Height;
        var x = right - margin - width;
        var y = work.Y + inset;
        var fallback = new Int32Rect(x, y, width, height);
        // Try down first, keeping the cards against the right. A tall right-edge dock instead moves the card left.
        var left = x;
        foreach (var obstacle in obstacles.OrderBy(r => r.Y))
        {
            if (x + width <= obstacle.X || x >= (obstacle.X + obstacle.Width) || y + height <= obstacle.Y || y >= (obstacle.Y + obstacle.Height)) continue;
            y = (obstacle.Y + obstacle.Height) + gap;
            if (obstacle.Height >= work.Height / 2) left = Math.Min(left, obstacle.X - gap - width);
        }
        if (y + height <= bottom) return new Int32Rect(x, y, width, height);
        if (left < work.X || left == x) return fallback;
        y = work.Y + inset;
        foreach (var obstacle in obstacles.OrderBy(r => r.Y))
        {
            if (left + width <= obstacle.X || left >= (obstacle.X + obstacle.Width) || y + height <= obstacle.Y || y >= (obstacle.Y + obstacle.Height)) continue;
            y = (obstacle.Y + obstacle.Height) + gap;
        }
        return y + height <= bottom ? new Int32Rect(left, y, width, height) : fallback;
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
            UsbKind.Bluetooth => UiText.Get("UsbToastBluetooth"),
            _ => UiText.Get("UsbToastAudio")
        };
        var title = string.IsNullOrWhiteSpace(arrival.Name) ? kind : arrival.Name;
        var name = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        _kind = kind;
        _detail = new TextBlock { Text = arrival.Kind == UsbKind.Storage ? UiText.Get("UsbToastPreparing") : arrival.Kind == UsbKind.Bluetooth ? BluetoothLine(arrival) : title == kind ? "" : kind, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
        _detail.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        var stack = new StackPanel();
        stack.Children.Add(name);
        stack.Children.Add(_detail);
        stack.Children.Add(_buttons);
        if (arrival.Kind != UsbKind.Storage)
            AddButton(UiText.Get("UsbToastSettings"), () => { Launch(arrival.Kind == UsbKind.Bluetooth ? "ms-settings:bluetooth" : "ms-settings:connecteddevices"); Dismiss(); });
        AddButton(UiText.Get("UsbToastDismiss"), Dismiss);
        UIElement body = stack;
        if (arrival.Kind == UsbKind.Bluetooth)
        {
            // A Bluetooth device shows what it is: a mouse, keyboard or headphones glyph beside the name.
            var glyph = Widgets.Ui.Icon(BluetoothWatcher.ParseDetail(arrival.Detail).Kind switch { "mouse" => "IconMouse", "keyboard" => "IconKeyboard", "headphones" => "IconHeadphones", _ => "IconBluetooth" }, 26);
            glyph.Margin = new Thickness(0, 2, 12, 0);
            glyph.VerticalAlignment = VerticalAlignment.Top;
            var row = new DockPanel();
            DockPanel.SetDock(glyph, Dock.Left);
            row.Children.Add(glyph);
            row.Children.Add(stack);
            body = row;
        }
        _sheet = new Border { Child = body, Padding = new Thickness(12, 10, 14, 11), CornerRadius = new CornerRadius(16), Background = Brushes.Transparent };
        Content = _sheet;
        System.Windows.Automation.AutomationProperties.SetName(this, title == kind ? kind : $"{kind}: {title}");
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Restack, DispatcherPriority.Loaded);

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
        Closed += (_, _) =>
        {
            _closed = true;
            _timer.Stop();
            Open.Remove(this);
            _lookup?.Cancel();
            UsbStorage.CountChanged -= gone;
            if (Open.Count == 0) Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplayChanged;
            else Restack();
        };
    }

    /// <summary>"Headphones · Battery 80%": what the device is and how full it is (the level only when Windows reports one).</summary>
    internal static string BluetoothLine(UsbArrival arrival)
    {
        var (kind, percent) = BluetoothWatcher.ParseDetail(arrival.Detail);
        var type = UiText.Get("BtKind_" + (kind == "other" ? "device" : kind));
        return percent is { } level ? type + "  ·  " + UiText.Format("BtBattery", UiText.Percent(level)) : type;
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
        Close();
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
                // Every mounted volume is collected for the whole ten-second window (it ends early once the set stops growing).
                var settle = new DriveLetterSettle();
                for (var attempt = 0; attempt < 20 && !cts.IsCancellationRequested; attempt++)
                {
                    if (settle.Add(DriveLetters(_arrival.PnpId))) break;
                    await Task.Delay(500, cts.Token);
                }
                if (settle.Letters.Count > 0)
                {
                    var letters = settle.Letters.ToList();
                    // Free space and the eject check can be slow on a busy stick: they are read here, never on the window thread.
                    var free = FreeSpaceText(letters[0]);
                    var eject = CanEject(_arrival.PnpId);
                    _ = dispatcher.BeginInvoke(() => { if (IsCurrent(cts)) LettersFound(letters, eject, free); });
                    return;
                }
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                // Fall through to the name-only card if the disk lookup fails.
                AppLog.Write($"USB toast lookup: {ex.Message}");
            }
            // No letter in ten seconds: show the name only.
            _ = dispatcher.BeginInvoke(() =>
            {
                if (!IsCurrent(cts)) return;
                _looking = false;
                _detail.Text = _kind;
                RestartTimer();
            });
        }, cts.Token);
    }

    /// <summary>True while this lookup still belongs to the toast on screen (not closed, not replaced or cancelled).</summary>
    private bool IsCurrent(CancellationTokenSource lookup) => !_closed && ReferenceEquals(lookup, _lookup) && !lookup.IsCancellationRequested;

    private static string FreeSpaceText(string letter)
    {
        try { return $"{letter}  ·  {string.Format(UiText.Get("UsbToastFree"), FormatSize(new DriveInfo(letter).AvailableFreeSpace))}"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return letter; }
    }

    private void LettersFound(List<string> letters, bool canEject, string detail)
    {
        if (_closed) return;
        _looking = false;
        _detail.Text = detail;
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
        if (_closed || _actionPending) return;
        _actionPending = true;
        var id = _arrival.PnpId;
        _ = Task.Run(() => DriveLetters(id).Contains(letter, StringComparer.OrdinalIgnoreCase)).ContinueWith(done => Dispatcher.BeginInvoke(() =>
        {
            if (_closed) return;
            if (done.IsCompletedSuccessfully && done.Result) { Launch(letter + "\\"); Dismiss(); }
            else Dismiss(); // the device was removed or the letter changed
        }));
    }

    private void EjectNow()
    {
        if (_closed || _actionPending) return;
        _actionPending = true;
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
            if (_closed) return;
            _actionPending = false;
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
            using var search = new ManagementObjectSearcher($"SELECT DeviceID FROM Win32_DiskDrive WHERE PNPDeviceID = '{escaped}'");
            // Every collection Get and GetRelated return is disposed too, not only the objects inside it.
            using var disks = search.Get();
            foreach (ManagementObject disk in disks)
            {
                using (disk)
                {
                    using var partitions = disk.GetRelated("Win32_DiskPartition");
                    foreach (ManagementObject partition in partitions)
                    {
                        using (partition)
                        {
                            using var volumes = partition.GetRelated("Win32_LogicalDisk");
                            foreach (ManagementObject logical in volumes)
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

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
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
