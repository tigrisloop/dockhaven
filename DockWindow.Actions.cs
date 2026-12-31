using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Dockhaven.Services;

namespace Dockhaven;

internal sealed partial class DockWindow
{
    private ContextMenu Menu()
    {
        var menu = new ContextMenu();
        TrackMenu(menu);
        return menu;
    }

    private void TrackMenu(ContextMenu menu)
    {
        _openMenu = menu;
        menu.FlowDirection = Prefs.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        menu.FontFamily = FontFamily;
        menu.Closed -= MenuClosed;
        menu.Closed += MenuClosed;
    }

    private void MenuClosed(object? sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, _openMenu)) _openMenu = null;
        StartHide();
    }

    private void BuildMenu()
    {
        if (ContextMenu is not { } menu) return;
        TrackMenu(menu);
        menu.Items.Clear();
        var displayMenu = new MenuItem { Header = _app.T("This display’s dock", "شريط هذه الشاشة") };
        var appsMenu = new MenuItem { Header = UiText.Get("MenuCatApps") };
        var toolsMenu = new MenuItem { Header = UiText.Get("MenuCatDesktop") };
        menu.Items.Add(displayMenu);
        menu.Items.Add(appsMenu);
        menu.Items.Add(toolsMenu);
        _app.AddPipMenu(menu, 0);
        menu.Items.Add(new Separator());
        Add(menu, _app.T("Settings", "الإعدادات"), () => _app.ShowSettings());
        // The wallpaper belongs to the full dock (it starts, stops and pauses it for a full-screen app); the compact dock has no
        // control over it, so Pause/Resume is offered only while the full dock is the one running it.
        if (_app.FeatureDock is not null && _app.FeaturePreferences.Current.LiveWallpaper)
        {
            var paused = LiveWallpaper.UserPaused;
            Add(toolsMenu, UiText.Get(paused ? "LiveWallpaperResume" : "LiveWallpaperPause"), () =>
            {
                var current = _app.FeaturePreferences.Current;
                if (current.LiveWallpaper) LiveWallpaper.SetUserPaused(!paused, current.LiveWallpaperPath);
            });
        }
        // Written out as literal T() calls: that is how the translations' base (tools/en_keys.json) finds them.
        foreach (var (edge, name) in new[] { (Edge.Bottom, _app.T("Bottom", "أسفل")), (Edge.Top, _app.T("Top", "أعلى")),
            (Edge.Left, _app.T("Left", "يسار")), (Edge.Right, _app.T("Right", "يمين")) })
            Add(displayMenu, name, () => SaveProfile(edge, IconSize));
        foreach (var size in new[] { 32, 42, 54, 64 })
            Add(displayMenu, _app.T("Icon size", "حجم الأيقونات") + " " + size, () => SaveProfile(DockEdge, size));
        Add(displayMenu, Profile?.PinsOnly == true ? _app.T("Show running apps", "إظهار التطبيقات قيد التشغيل")
            : _app.T("Show pinned apps only", "عرض التطبيقات المثبتة فقط"),
            () => SaveProfile(DockEdge, IconSize, Profile?.PinsOnly != true));
        if (Profile is not null)
            Add(displayMenu, AutoHideOn ? _app.T("Do not hide this dock", "عدم إخفاء هذا الشريط") : _app.T("Hide this dock automatically", "إخفاء هذا الشريط تلقائيًا"),
                () => _app.Change(() => Prefs.MonitorDocks[Display.Key] = Profile with { AutoHide = !AutoHideOn }));
        if (Profile is null)
            Add(displayMenu, _app.T("Use separate pins", "استخدام اختصارات منفصلة"), () => SaveProfile(DockEdge, IconSize));
        else
            Add(displayMenu, _app.T("Use shared layout and pins", "استخدام التخطيط والاختصارات المشتركة"),
                () => _app.Change(() => Prefs.MonitorDocks.Remove(Display.Key)));
        Add(toolsMenu, _app.T("Notifications", "الإشعارات"), () => NotificationCenter.Shared.Toggle());
        DockUtilities.AddTo(toolsMenu.Items, _app, this);
        Add(appsMenu, _app.T("Pin an app or shortcut…", "تثبيت تطبيق أو اختصار…"), PickPin);
        Add(toolsMenu, "أوقات الصلاة", () => Prayer.Show(_app));
        Add(toolsMenu, string.Format(UiText.Get("MenuCity"), _app.FeaturePreferences.Current.WidgetOptions.WeatherCity), () =>
        {
            if (CityPicker.Pick(_app, this) is not { } city) return;
            var current = _app.FeaturePreferences.Current;
            if (_app.FeaturePreferences.Save(current with { Widgets = current.WidgetOptions with { WeatherCity = city.Saved } }) is { } error)
                MessageBox.Show(this, UiText.LocalizeError(error), Title);
        });
        // Only while a removable USB drive is connected (kept current by device-change events).
        if (UsbStorage.Count > 0) toolsMenu.Items.Add(EjectMenu());
        menu.Items.Add(new Separator());
        Add(menu, _app.T("Exit Dockhaven", "إنهاء Dockhaven"), _app.ExitFromMenu);
    }

    private MenuItem EjectMenu()
    {
        var usb = new MenuItem { Header = _app.T("Safely eject USB", "إخراج USB بأمان") };
        usb.Items.Add(new MenuItem { Header = "…" });
        usb.SubmenuOpened += async (_, _) =>
        {
            usb.Items.Clear();
            usb.Items.Add(new MenuItem { Header = _app.T("Looking for drives…", "جارٍ البحث عن محركات الأقراص…"), IsEnabled = false });
            IReadOnlyList<UsbStorage.Drive> drives;
            try { drives = await Task.Run(UsbStorage.Read); }
            catch (Exception ex) when (ex is System.Management.ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                usb.Items.Clear();
                usb.Items.Add(new MenuItem { Header = _app.T("USB drives could not be listed", "تعذّر عرض محركات USB"), IsEnabled = false });
                return;
            }
            usb.Items.Clear();
            foreach (var drive in drives)
                Add(usb, drive.Label, async () =>
                {
                    var success = await Task.Run(() => UsbStorage.Eject(drive));
                    if (success) UsbStorage.Refresh();
                    MessageBox.Show(success ? _app.T("You can safely remove this drive.", "يمكنك إزالة محرك الأقراص بأمان.") :
                        _app.T("Windows could not eject the drive. Close files and apps using it, then try again.",
                            "تعذّر إخراج محرك الأقراص. أغلق الملفات والتطبيقات التي تستخدمه وحاول مجددًا."), "Dockhaven");
                });
            if (drives.Count == 0)
                usb.Items.Add(new MenuItem { Header = _app.T("No removable USB drives", "لا توجد محركات USB قابلة للإزالة"), IsEnabled = false });
        };
        return usb;
    }

    private void SaveProfile(Edge edge, int size, bool? pinsOnly = null) => _app.Change(() =>
        Prefs.MonitorDocks[Display.Key] = new(edge, size, [.. DockPins], pinsOnly ?? Profile?.PinsOnly ?? false, Profile?.AutoHide));

    private void BuildAppMenu(ContextMenu menu, Pin pin, bool pinned)
    {
        TrackMenu(menu);
        menu.Items.Clear();
        foreach (var window in Windows(pin))
            Add(menu, window.Title, () => NativeWindowTracker.Activate(window.Handle));
        Add(menu, _app.T("Open new window", "فتح نافذة جديدة"), () => Launch(pin.Target));
        if (Windows(pin).FirstOrDefault() is { ExecutablePath: { } executable } ruleWindow)
        {
            _app.Placement.AddRuleMenu(menu, executable, ruleWindow.Handle);
            AlwaysOnTop.AddMenu(menu, ruleWindow.Handle, message => Widgets.Ui.ShowHud("IconPin", message));
        }
        _app.AddPipMenu(menu, Windows(pin).FirstOrDefault()?.Handle ?? 0);
        var index = DockPins.IndexOf(pin);
        if (pinned)
        {
            if (index > 0) Add(menu, _app.T("Move earlier", "نقل للأمام"), () => MovePin(index, -1));
            if (index >= 0 && index < DockPins.Count - 1) Add(menu, _app.T("Move later", "نقل للخلف"), () => MovePin(index, 1));
            Add(menu, _app.T("Unpin", "إلغاء التثبيت"), () => _app.Change(() => DockPins.Remove(pin)));
        }
        else Add(menu, _app.T("Pin to dock", "تثبيت على الشريط"), () => PinTarget(pin.Target, pin.Name));
        if (Windows(pin).Any())
            Add(menu, _app.T("Close windows", "إغلاق النوافذ"), () =>
            {
                foreach (var window in Windows(pin)) NativeWindowTracker.RequestClose(window.Handle);
            });
        if (Windows(pin).Any() && File.Exists(pin.Target))
            Add(menu, UiText.Get("Terminate"), () =>
            {
                var result = ProcessTermination.Run(pin.Target, pin.Name);
                if (ProcessTermination.MessageKey(result) is { } key) Widgets.Ui.ShowHud("IconTerminate", UiText.Get(key));
            });
    }

    private void MovePin(int index, int direction) => _app.Change(() =>
    {
        var next = index + direction;
        (DockPins[index], DockPins[next]) = (DockPins[next], DockPins[index]);
    });

    private static void Add(ItemsControl menu, string label, Action callback)
    {
        var item = new MenuItem { Header = label };
        item.Click += (_, _) => callback();
        menu.Items.Add(item);
    }

    private void PickPin()
    {
        var dialog = new OpenFileDialog { Title = _app.T("Pin an app or shortcut", "تثبيت تطبيق أو اختصار"),
            Filter = _app.T("Apps and shortcuts", "التطبيقات والاختصارات") + "|*.exe;*.lnk;*.url", Multiselect = true };
        if (dialog.ShowDialog() == true)
            foreach (var target in dialog.FileNames) PinTarget(target);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        foreach (var target in files) PinTarget(target);
        e.Handled = true;
    }

    internal void PinTarget(string target, string? name = null)
    {
        if (DockPins.Any(pin => SameApp(pin.Target, target))) return;
        if (!ShortcutPolicy.Allowed(target) || !(InstalledApp.IsShellTarget(target) ||
            QuickSearchActions.IsKnownTarget(target) || File.Exists(target) || Directory.Exists(target))) return;
        _app.Change(() => DockPins.Add(new(name ?? Path.GetFileNameWithoutExtension(target), target)));
    }

    private void Launch(string target)
    {
        using var busy = UiWatchdog.Doing(UiWork.Launch);
        if (!ShortcutPolicy.Allowed(target)) return;
        try
        {
            if (InstalledApp.IsShellTarget(target)) InstalledApp.LaunchShellTarget(target);
            else Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            using var box = UiWatchdog.Doing(UiWork.Unnoted); // it runs its own message loop: the launch is over
            MessageBox.Show(_app.T("Windows could not open this shortcut.", "تعذّر على Windows فتح هذا الاختصار."), "Dockhaven");
        }
    }

    internal void OpenStart(bool dockhaven = false)
    {
        using var busy = UiWatchdog.Doing(UiWork.StartMenu);
        var settings = _app.FeaturePreferences.Current with { DockGlass = Prefs.Glass };
        if (App.OpensWindowsStart(settings, dockhaven))
        {
            ShowNativeStart();
            return;
        }
        if (_collapsed)
        {
            SetCollapsed(false);
            UpdateLayout();
            StartHide();
        }
        StartMenuWindow.Toggle((FrameworkElement)_items.Children[0], DockEdge, settings,
            DockPins.Select(pin => new StartMenuWindow.Entry(Label(pin), () => Launch(pin.Target), Target: pin.Target)),
            PinTarget, target => DockPins.Any(pin => SameApp(pin.Target, target)));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint hwnd, uint message, nint wParam, nint lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern nint FindWindow(string name, string? title);

    private static void ShowNativeStart()
    {
        var taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar != 0) PostMessage(taskbar, 0x0112, 0xF130, 0);
    }
}
