using System.Windows;
using System.Windows.Controls;

namespace Dockhaven.Services;

internal static class DockUtilities
{
    internal static void AddTo(ItemCollection items, App app, Window owner)
    {
        Add(UiText.Get("StorageTitle"), StorageWindow.Open);
        Add(UiText.Get("UninstallTitle"), () => UninstallerWindow.Open());
        Add(UiText.Get("StartupAppsTitle"), StartupAppsWindow.Open);
        Add(app.T("Monitor brightness", "سطوع الشاشات"), () => ShowBrightness(app, owner));
        Add(app.T("App audio outputs", "أجهزة إخراج التطبيقات"), () => Dockhaven.Widgets.Ui.Open("ms-settings:apps-volume"));
        Add(UiText.Get("SetPage_AppUpdates"), AppUpdatesWindow.Open);

        void Add(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => action();
            items.Add(item);
        }
    }

    private static Window Panel(App app, Window owner, string title, double width, double height, FrameworkElement content) =>
        new()
        {
            Owner = owner, Title = title, Width = width, Height = height, Content = content, ShowInTaskbar = false,
            FlowDirection = app.Prefs.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            FontFamily = owner.FontFamily, WindowStartupLocation = WindowStartupLocation.CenterScreen
        };

    private static void ShowBrightness(App app, Window owner)
    {
        var list = new StackPanel { Margin = new Thickness(16) };
        var window = Panel(app, owner, app.T("Monitor brightness", "سطوع الشاشات"), 400, 340,
            new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        list.Children.Add(new TextBlock { Text = app.T("Reading displays…", "جارٍ قراءة الشاشات…") });
        window.Loaded += async (_, _) =>
        {
            var displays = Displays.Read();
            var controls = await Task.Run(() => MonitorBrightness.Read(displays));
            if (!window.IsVisible) return;
            list.Children.Clear();
            foreach (var control in controls)
            {
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
                var title = new TextBlock { Text = control.Name };
                var slider = new Slider { Minimum = 0, Maximum = 100, Value = control.Percent, TickFrequency = 1, IsSnapToTickEnabled = true };
                var apply = new Button { Content = app.T("Apply brightness", "تطبيق السطوع") };
                var status = new TextBlock();
                apply.Click += async (_, _) =>
                {
                    apply.IsEnabled = false;
                    var value = (int)slider.Value;
                    var ok = await Task.Run(() => MonitorBrightness.Set(control, value));
                    status.Text = ok ? app.T("Applied", "تم التطبيق") : app.T("Display did not accept the change.", "تعذّر تغيير سطوع الشاشة.");
                    apply.IsEnabled = true;
                };
                row.Children.Add(title);
                row.Children.Add(slider);
                row.Children.Add(apply);
                row.Children.Add(status);
                list.Children.Add(row);
            }
            if (controls.Count == 0)
                list.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = app.T(
                    "No brightness controls detected. Enable DDC/CI on external monitors and check the connection.", "لم يُعثر على عناصر تحكم بالسطوع. فعّل DDC/CI على الشاشات الخارجية وتحقق من التوصيل.") });
        };
        window.Show();
    }
}
