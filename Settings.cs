using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using Dockhaven.Services;

namespace Dockhaven;

internal sealed class Settings : Window
{
    private readonly App _app;
    private readonly StackPanel _form = new() { Margin = new(20) };
    private AppOptionsPanel? _options;
    private Preferences Prefs => _app.Prefs;

    internal Settings(App app)
    {
        _app = app;
        Width = 480;
        Height = 650;
        MinWidth = 315;
        MinHeight = 270;
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        // The same frosted look as the full Settings window.
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/Palettes/Dark.xaml", UriKind.Relative) });
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SettingsBackground");
        SetResourceReference(ForegroundProperty, "TextPrimary");
        SourceInitialized += (_, _) =>
        {
            // Dark title bar and the blurred glass backdrop of Windows 11, as in the full Settings window.
            if (SettingsBackdrop.TryEnable(this, Models.AppTheme.Dark) && Application.Current.Resources.Contains("SettingsGlassMaterial"))
                SetResourceReference(BackgroundProperty, "SettingsGlassMaterial");
        };
        Content = new ScrollViewer { Content = _form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Build();
    }

    internal void RefreshLanguage() => Build();

    internal void RefreshDisplays(Display[] displays) => _options?.RefreshDisplays(displays);

    private void Build()
    {
        _form.Children.Clear();
        Title = T("Dockhaven Settings", "إعدادات Dockhaven");
        FontFamily = Prefs.Arabic ? DockWindow.Arabic : new(new Uri("pack://application:,,,/"), "./Assets/Fonts/#Inter");
        FlowDirection = Prefs.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Language = XmlLanguage.GetLanguage(Prefs.Arabic ? "ar-IQ" : "en-US");
        FontSize = 14;
        var heading = new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 14) };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        _form.Children.Add(heading);
        var arabic = Check(T("Arabic interface (العربية)", "واجهة عربية (العربية)"), Prefs.Arabic, on =>
        {
            _app.Change(() => Prefs.Arabic = on);
            Dispatcher.BeginInvoke(Build);
        });
        _form.Children.Add(arabic);
        _form.Children.Add(_options = new AppOptionsPanel(_app));
        _form.Children.Add(new TextBlock { Text = T("About", "حول التطبيق"), FontWeight = FontWeights.SemiBold, Margin = new(0, 16, 0, 5) });
        var about = new Button { Content = T("About Dockhaven", "عن Dockhaven"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new(12, 5, 12, 5) };
        about.Click += (_, _) => AboutWindow.Show(_app);
        _form.Children.Add(about);
        if (Prefs.AdvancedDock)
        {
            var customize = new Button { Content = T("Customize full-feature dock", "تخصيص الشريط الكامل"), Margin = new(0, 6, 0, 4) };
            customize.Click += (_, _) => _app.FeatureDock?.OpenFeatureSettings();
            _form.Children.Add(customize);
        }
        Row(T("Dock edge", "موضع الشريط"), Choices(
            [T("Bottom", "أسفل"), T("Top", "أعلى"), T("Left", "يسار"), T("Right", "يمين")],
            (int)Prefs.Edge, i => _app.Change(() => Prefs.Edge = (Edge)i)));
        var size = new Slider { Minimum = 26, Maximum = 70, TickFrequency = 2, IsSnapToTickEnabled = true,
            AutoToolTipPlacement = System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft, Value = Prefs.Size, MinWidth = 235 };
        size.ValueChanged += (_, _) => _app.Change(() => Prefs.Size = (int)size.Value);
        Row(T("Icon size", "حجم الأيقونات"), size);
        _form.Children.Add(Check(T("Auto-hide", "إخفاء تلقائي"), Prefs.AutoHide, v => _app.Change(() => Prefs.AutoHide = v)));
        AddStartup();
        var start = _app.FeaturePreferences;
        var startChoice = Choices(["Dockhaven", "Windows"], start.Current.UseWindowsStart ? 1 : 0,
            index => SaveStart(start.Current with { UseWindowsStart = index == 1 }));
        var startLabel = T("Start menu", "قائمة ابدأ");
        AutomationProperties.SetName(startChoice, startLabel);
        _form.Children.Add(new TextBlock { Text = startLabel, Margin = new(0, 5, 0, 3) });
        _form.Children.Add(startChoice);
        _form.Children.Add(Check(T("Show recently opened apps", "إظهار التطبيقات المفتوحة مؤخرًا"), start.Current.ShowRecentStartApps,
            value => SaveStart(start.Current with { ShowRecentStartApps = value })));
        _form.Children.Add(Check(T("Live glass", "زجاج شفاف حي"), Prefs.Glass, v => _app.Change(() => Prefs.Glass = v)));
        _form.Children.Add(Check(T("Genie animation", "حركة جيني"), Prefs.Genie, v => _app.Change(() => Prefs.Genie = v)));
        // The compact dock has Quick Search and keeps its recent searches too.
        _form.Children.Add(new TextBlock { Text = UiText.Get("SetPage_QuickSearchShelf"), FontWeight = FontWeights.SemiBold, Margin = new(0, 15, 0, 5) });
        SettingsWindow.QuickSearchShelfControls(_form, start.Current.QuickSearchShelf?.KeepHistory == true, QuickSearchHistory.Shared,
            on => SaveStart(start.Current with { QuickSearchShelf = (start.Current.QuickSearchShelf ?? new()) with { KeepHistory = on } }),
            cleared => Widgets.Ui.ShowHud("IconTrash", UiText.Get(cleared ? "QuickSearchShelfCleared" : "QuickSearchShelfClearFailed")));
        _form.Children.Add(new TextBlock { Text = T("Dock effects", "مؤثرات الشريط"), FontWeight = FontWeights.SemiBold, Margin = new(0, 15, 0, 5) });
        string[] translated = [UiText.Get("DockEffectOff"), .. EffectsLayer.Kinds.Select(kind =>
            UiText.Get("DockEffect" + char.ToUpperInvariant(kind[0]) + kind[1..]))];
        var kindIndex = Array.IndexOf(EffectsLayer.Kinds, EffectsLayer.SaveKinds(EffectsLayer.ReadKinds(Prefs.Effects))) + 1;
        _form.Children.Add(Choices(translated, kindIndex, index =>
            _app.Change(() => Prefs.Effects = index == 0 ? "off" : EffectsLayer.Kinds[index - 1])));
        _form.Children.Add(new TextBlock { Text = "© 2026 Created by Abbas Abdulkareem - IT Engineer and Vibe Coder", FontSize = 12, Opacity = .6, FlowDirection = FlowDirection.LeftToRight,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 18, 0, 0) });
    }

    private bool SaveStart(Models.DockSettings settings)
    {
        if (_app.FeaturePreferences.Save(settings) is not { } error) return true;
        MessageBox.Show(this, UiText.LocalizeError(error), Title);
        Build();
        return false;
    }

    private void AddStartup()
    {
        try
        {
            var check = Check(T("Start with Windows", "التشغيل مع Windows"), Preferences.StartsAtLogin(), on =>
            {
                try { Preferences.SetStartup(on); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
                {
                    MessageBox.Show(this, T("Windows could not update startup.", "تعذّر تحديث إعدادات بدء التشغيل."), Title);
                    Dispatcher.BeginInvoke(Build);
                }
            });
            if (_app.Smoke) check.IsEnabled = false;
            _form.Children.Add(check);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            _form.Children.Add(new TextBlock { Text = T("Startup settings are unavailable.", "إعدادات بدء التشغيل غير متاحة.") });
        }
    }

    private string T(string english, string arabic) => _app.T(english, arabic);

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
        _form.Children.Add(caption);
        AutomationProperties.SetLabeledBy(element, caption);
        _form.Children.Add(element);
    }
}
