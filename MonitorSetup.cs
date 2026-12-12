using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Services;
using static Dockhaven.DesktopWidgets.Desk;

namespace Dockhaven;

internal static class MonitorSetup
{
    internal static void Show(App app, Window? owner)
    {
        var displays = Displays.Read();
        if (displays.Length == 0) return;
        var title = L("Ekran düzeni", "Monitor setup", "إعداد الشاشات");
        var dialog = MainWindow.LayoutDialog(title, out var body, owner);
        var area = displays.Select(d => new Rect(d.Work.X, d.Work.Y, d.Work.Width, d.Work.Height))
            .Aggregate(Rect.Union);
        var scale = Math.Min(480d / area.Width, 200d / area.Height);
        var map = new Canvas { Width = area.Width * scale, Height = area.Height * scale };
        body.Children.Add(new ScrollViewer { Content = map, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var labels = new List<Window>();
        var modes = new[] { "primary", "all" }.Concat(displays.Select(d => d.Key)).ToArray();
        var scope = new ComboBox
        {
            ItemsSource = new[] { app.T("Primary display", "الشاشة الرئيسية"), app.T("All displays", "كل الشاشات") }
                .Concat(displays.Select((d, i) => $"{i + 1} · {d.Work.Width} × {d.Work.Height}")),
            SelectedIndex = Math.Max(0, Array.IndexOf(modes, displays.FirstOrDefault(d => d.Id == app.Prefs.Screen).Key ?? app.Prefs.Screen)),
            Margin = new Thickness(0, 8, 0, 8)
        };
        AutomationProperties.SetName(scope, app.T("Dock displays", "شاشات الشريط"));
        body.Children.Add(scope);
        var dock = new DockPreview();
        var settings = app.FeatureDock is null ? new Models.DockSettings { Edge = (Models.DockEdge)app.Prefs.Edge } : app.FeaturePreferences.Current;
        dock.Show(settings, settings.WidgetOptions.VisibleWidgets.Count());
        body.Children.Add(dock);
        if (app.FeatureDock is not null)
            body.Children.Add(new TextBlock
            {
                Text = app.T("The full dock stays on the primary display. Select other displays to show the compact dock there.",
                    "يبقى الشريط الكامل على الشاشة الرئيسية. اختر الشاشات الأخرى لإظهار الشريط المصغر عليها."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0)
            });
        var identify = new Button { Content = app.T("Identify displays", "تحديد الشاشات"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        body.Children.Add(identify);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) => ClearLabels();
        identify.Click += (_, _) =>
        {
            ClearLabels();
            foreach (var (display, index) in displays.Select((display, index) => (display, index)))
            {
                if (!Displays.TryGetAreas(display.Handle, out _, out var work)) continue;
                var badge = new Window
                {
                    Content = new TextBlock
                    {
                        Text = (index + 1).ToString(), FontSize = 54, Foreground = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                    },
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true, ShowActivated = false,
                    ShowInTaskbar = false, Background = Brushes.Black, Width = 104, Height = 96
                };
                var handle = new WindowInteropHelper(badge).EnsureHandle();
                var dpi = Math.Max(96, Displays.MonitorDpi(display, handle));
                var width = (int)(104 * dpi / 96);
                var height = (int)(96 * dpi / 96);
                try
                {
                    Displays.Move(handle, new Int32Rect(work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height));
                    badge.Show();
                    labels.Add(badge);
                }
                catch (System.ComponentModel.Win32Exception) { badge.Close(); }
            }
            timer.Start();
        };
        dialog.Closed += (_, _) => ClearLabels();
        for (var i = 0; i < displays.Length; i++)
        {
            var index = i;
            var display = displays[i];
            var tile = new Button
            {
                Width = Math.Max(1, display.Work.Width * scale - 3), Height = Math.Max(1, display.Work.Height * scale - 3),
                Content = (index + 1).ToString(), ToolTip = $"{index + 1} · {display.Work.Width} × {display.Work.Height}"
            };
            AutomationProperties.SetName(tile, app.T("Display ", "الشاشة ") + (index + 1));
            tile.Click += (_, _) => scope.SelectedIndex = index + 2;
            Canvas.SetLeft(tile, (display.Work.X - area.X) * scale);
            Canvas.SetTop(tile, (display.Work.Y - area.Y) * scale);
            map.Children.Add(tile);
        }
        scope.SelectionChanged += (_, _) => RefreshMap();
        RefreshMap();
        MainWindow.AddDialogActions(dialog, body, UiText.Get("Apply"), () =>
        {
            if (scope.SelectedIndex < 0) return false;
            var target = modes[scope.SelectedIndex];
            app.Change(() => app.Prefs.Screen = target);
            return true;
        });
        dialog.ShowDialog();

        void ClearLabels()
        {
            timer.Stop();
            foreach (var badge in labels) badge.Close();
            labels.Clear();
        }

        void RefreshMap()
        {
            if (scope.SelectedIndex < 0) return;
            var selected = Displays.Select(displays, modes[scope.SelectedIndex]);
            for (var i = 0; i < displays.Length; i++)
            {
                var tile = (Button)map.Children[i];
                var enabled = selected.Contains(displays[i]) || (app.FeatureDock is not null && displays[i].Primary);
                tile.BorderThickness = new Thickness(enabled ? 3 : 1);
                if (enabled) tile.SetResourceReference(Control.BorderBrushProperty, "WidgetAccent");
                else tile.ClearValue(Control.BorderBrushProperty);
                AutomationProperties.SetHelpText(tile, enabled ? app.T("Dock shown", "يظهر الشريط") : app.T("Dock hidden", "الشريط مخفي"));
            }
        }
    }
}
