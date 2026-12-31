using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

internal sealed class AppOptionsPanel : StackPanel
{
    internal enum Section { Dock, Widgets, Prayer, General, About }

    private readonly App _app;
    private readonly Section _section;
    private readonly ComboBox _screens = new() { MinWidth = 235 };
    private string[] _choices = [];
    private bool _building;
    private Preferences Prefs => _app.Prefs;

    internal AppOptionsPanel(App app, Section section)
    {
        _app = app;
        _section = section;
        Build();
    }

    private string T(string english, string arabic) => _app.T(english, arabic);

    internal void Rebuild() => Build();

    private void Build()
    {
        _building = true;
        Children.Clear();
        if (_section == Section.Dock) BuildDock();
        if (_section == Section.Widgets) BuildWidgets();
        if (_section == Section.Prayer) BuildPrayer();
        if (_section == Section.About)
        {
            AddUpdateToggles(this);
            AddReset();
        }
        _building = false;
    }

    private void BuildDock()
    {
        _screens.SelectionChanged -= SelectDisplay;
        _choices = [];
        RefreshDisplays(Displays.Read());
        _screens.SelectionChanged += SelectDisplay;
        Row(T("Display", "الشاشة"), _screens);
        var setup = new Button { Content = T("Monitor setup…", "إعداد الشاشات…"), HorizontalAlignment = HorizontalAlignment.Left };
        setup.Click += (_, _) =>
        {
            MonitorSetup.Show(_app, Owner);
            Build();
        };
        Children.Add(setup);
        var displays = Displays.Read();
        var destinations = new[] { "active", "primary" }.Concat(displays.Select(d => d.Key)).ToArray();
        var startDisplay = new ComboBox { ItemsSource = new[] { T("Active window", "النافذة النشطة"), T("Primary display", "الشاشة الرئيسية") }
            .Concat(displays.Select(d => d.Id)).ToArray(), SelectedIndex = Array.IndexOf(destinations, Prefs.KeyboardStartDisplay) };
        startDisplay.SelectionChanged += (_, _) =>
        {
            if (startDisplay.SelectedIndex >= 0) _app.Change(() => Prefs.KeyboardStartDisplay = destinations[startDisplay.SelectedIndex]);
        };
        Row(T("Windows key opens Start on", "يفتح مفتاح Windows القائمة على"), startDisplay);
        // Turning it on replaces the taskbar in one step.
        Children.Add(Check(T("Replace the Windows taskbar", "استبدال شريط مهام Windows"), Prefs.ReplaceTaskbar, on =>
        {
            if (!on && _app.FeatureDock?.RestoreWindowsTaskbar() is { } error)
            {
                MessageBox.Show(Owner, UiText.LocalizeError(error), "Dockhaven");
                Dispatcher.BeginInvoke(Build);
                return;
            }
            _app.Change(() => Prefs.ReplaceTaskbar = on);
            if (on) _app.FeatureDock?.StartReplacementMode();
            Dispatcher.BeginInvoke(Build);
        }));
        IndicatorStyle[] indicators = [IndicatorStyle.Dot, IndicatorStyle.Line, IndicatorStyle.Glow, IndicatorStyle.Dots, IndicatorStyle.None];
        Row(UiText.Get("IndicatorStyleLabel"), Choices(indicators.Select(i => UiText.Get("Indicator" + i)).ToArray(),
            Math.Max(0, Array.IndexOf(indicators, Prefs.RunningIndicator)), i => _app.Change(() => Prefs.RunningIndicator = indicators[i])));
        Children.Add(Check(T("Show running apps", "إظهار التطبيقات قيد التشغيل"), Prefs.RunningApps, v => _app.Change(() => Prefs.RunningApps = v)));
    }

    private void BuildWidgets()
    {
        Row(T("Date style", "نمط التاريخ"), Choices([T("Widget default", "الافتراضي"), "02/12/2026", "2026-12-02", T("Long, with year", "طويل مع السنة")],
            Prefs.DateStyle, i => _app.Change(() => Prefs.DateStyle = i)));
        Children.Add(Check(T("Internet latency", "زمن استجابة الإنترنت"), Prefs.Internet, v => _app.Change(() => Prefs.Internet = v)));
    }

    private void BuildPrayer()
    {
        Row(T("Hijri date adjustment (moon sighting)", "تعديل التاريخ الهجري (رؤية الهلال)"), Choices(["-2", "-1", "0", "+1", "+2"],
            Math.Clamp(Prefs.HijriAdjust, -2, 2) + 2, i => _app.Change(() => Prefs.HijriAdjust = i - 2)));
        int[] reminderMinutes = [0, 5, 10, 15, 30];
        Row(T("Remind me before the prayer", "التنبيه قبل الصلاة"), Choices(
            [T("At the time only", "عند الوقت فقط"), T("5 minutes", "5 دقائق"), T("10 minutes", "10 دقائق"), T("15 minutes", "15 دقيقة"), T("30 minutes", "30 دقيقة")],
            Math.Max(0, Array.IndexOf(reminderMinutes, Prefs.PrayerReminderMinutes)), i => _app.Change(() => Prefs.PrayerReminderMinutes = reminderMinutes[i])));
        var azanRow = new WrapPanel();
        var azanStatus = new TextBlock { Opacity = 0.75, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Text = UiText.Get(Prefs.AzanCustom ? "AzanCustomOn" : "AzanCustomOff") };
        var azanPick = new Button { Content = UiText.Get("AzanCustomChoose"), Padding = new(12, 5, 12, 5), Margin = new(0, 0, 8, 4) };
        azanPick.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = UiText.Get("AzanCustomFilter") + " (*.mp3;*.wav;*.m4a)|*.mp3;*.wav;*.m4a", CheckFileExists = true };
            if (dialog.ShowDialog() != true) return;
            var problem = PrayerAzan.SetCustom(dialog.FileName, out _);
            if (problem is not null) { azanStatus.Text = UiText.Get(problem); return; }
            _app.Change(() => Prefs.AzanCustom = true);
            azanStatus.Text = UiText.Get("AzanCustomOn");
        };
        var azanClear = new Button { Content = UiText.Get("AzanCustomClear"), Padding = new(12, 5, 12, 5), Margin = new(0, 0, 8, 4) };
        azanClear.Click += (_, _) => { PrayerAzan.ClearCustom(); _app.Change(() => Prefs.AzanCustom = false); azanStatus.Text = UiText.Get("AzanCustomOff"); };
        azanRow.Children.Add(azanPick); azanRow.Children.Add(azanClear);
        Children.Add(new TextBlock { Text = UiText.Get("AzanCustomTitle"), Margin = new(0, 8, 0, 2) });
        Children.Add(azanRow);
        Children.Add(azanStatus);
        Children.Add(Check(UiText.Get("RamadanSwitch"), Prefs.RamadanMode, v => _app.Change(() => Prefs.RamadanMode = v)));
        int[] imsakMinutes = [0, 5, 10, 15, 20, 30];
        Row(UiText.Get("RamadanImsakBefore"), Choices(imsakMinutes.Select(m => UiText.Format("RamadanMinutes", m)).ToArray(),
            Math.Max(0, Array.IndexOf(imsakMinutes, Prefs.RamadanImsakMinutes)), i => _app.Change(() => Prefs.RamadanImsakMinutes = imsakMinutes[i])));
    }

    private void AddReset()
    {
        var reset = new Button { Content = T("Reset settings to default", "إعادة الإعدادات إلى الافتراضي"),
            Margin = new(0, 12, 0, 8), Padding = new(12, 5, 12, 5), HorizontalAlignment = HorizontalAlignment.Left };
        reset.Click += (_, _) => ResetSettings();
        Children.Add(reset);
    }

    private Window? Owner => Window.GetWindow(this);

    private void ResetSettings()
    {
        if (GlassDialog.Confirm("Dockhaven", T("Reset all Dockhaven settings to their defaults? Dockhaven will restart. A copy of your current settings is kept.",
                "هل تريد إعادة كل إعدادات Dockhaven إلى الافتراضي؟ سيُعاد تشغيل Dockhaven. تُحفظ نسخة من إعداداتك الحالية."), T("Yes", "نعم"), T("No", "لا"), owner: Owner) &&
            !_app.ResetSettings())
            MessageBox.Show(Owner, T("Could not reset settings. See the Dockhaven log for details.",
                "تعذّرت إعادة الإعدادات. راجع سجل Dockhaven لمعرفة التفاصيل."), "Dockhaven");
    }

    internal void RefreshDisplays(Display[] displays)
    {
        string[] keys = ["primary", "all", .. displays.Select(d => d.Key)];
        if (keys.SequenceEqual(_choices)) return;
        _screens.SelectionChanged -= SelectDisplay;
        _choices = keys;
        _screens.ItemsSource = new[] { T("Primary display", "الشاشة الرئيسية"), T("All displays", "كل الشاشات") }
            .Concat(displays.Select(d => $"{d.Id.Replace(@"\\.\DISPLAY", T("Display ", "الشاشة "))} · {d.Work.Width} × {d.Work.Height}"))
            .ToArray();
        var selectedKey = displays.FirstOrDefault(d => d.Id == Prefs.Screen).Key ?? Prefs.Screen;
        _screens.SelectedIndex = Array.IndexOf(_choices, selectedKey) is var i && i >= 0 ? i : 0;
        if (!_building) Dispatcher.BeginInvoke(Build);
    }

    private void SelectDisplay(object sender, SelectionChangedEventArgs e)
    {
        if (_screens.SelectedIndex >= 0)
            _app.Change(() => Prefs.Screen = _choices[_screens.SelectedIndex]);
    }

    private void AddUpdateToggles(Panel panel)
    {
        panel.Children.Add(Check(T("Notify me when a new version is released", "أبلغني عند صدور إصدار جديد"), Prefs.UpdateNotify, v => _app.Change(() => Prefs.UpdateNotify = v)));
        panel.Children.Add(Check(T("Install updates automatically", "ثبّت التحديثات تلقائياً"), Prefs.AutoUpdate, v => _app.Change(() => Prefs.AutoUpdate = v)));
    }

    private static ComboBox Choices(string[] labels, int index, Action<int> changed)
    {
        var combo = new ComboBox { ItemsSource = labels, SelectedIndex = index, MinWidth = 235 };
        combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) changed(combo.SelectedIndex); };
        return combo;
    }

    private static CheckBox Check(string label, bool enabled, Action<bool> changed)
    {
        var check = new CheckBox { Content = label, IsChecked = enabled, Margin = new(0, 5, 0, 5) };
        check.Checked += (_, _) => changed(true);
        check.Unchecked += (_, _) => changed(false);
        return check;
    }

    private void Row(string label, FrameworkElement element)
    {
        var caption = new Label { Content = label, Target = element, Padding = new(0), Margin = new(0, 8, 0, 3) };
        Children.Add(caption);
        AutomationProperties.SetLabeledBy(element, caption);
        Children.Add(element);
    }
}
