using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

public partial class SettingsWindow : Window
{
    private readonly ApplicationPreferences _preferences;
    private readonly StartupRegistration _startup = new();
    private bool _startupEnabled;
    private bool _startupAvailable;
    private DockSettings _applied;
    private bool _closingApplication;
    private bool _initializing = true;
    private bool _sourceReady;
    private HwndSource? _source;
    private readonly List<string> _widgetOrder;
    private readonly HashSet<string> _hiddenWidgets;
    private readonly DockPreview _preview = new();

    public SettingsWindow(ApplicationPreferences preferences)
    {
        _preferences = preferences;
        _applied = preferences.Current;
        InitializeComponent();
        foreach (var (language, info) in UiText.Languages)
        {
            var radio = new System.Windows.Controls.RadioButton
            {
                GroupName = "Language", Content = info.Name, Tag = language, Style = (Style)FindResource("SettingsListChoice"),
                HorizontalContentAlignment = HorizontalAlignment.Left
            };
            System.Windows.Automation.AutomationProperties.SetName(radio, info.Name);
            LanguageGrid.Children.Add(radio);
        }
        InitTimeFormat();
        InitAbout();
        // The About panel and the clock-style examples are built in code, so they are rebuilt when the language changes.
        System.ComponentModel.PropertyChangedEventHandler languageChanged = (_, _) =>
        {
            AboutPanel.Children.Clear();
            InitAbout();
            FillClockCities();
            FillClockStyleExamples();
        };
        Services.UiText.Current.PropertyChanged += languageChanged;
        Closed += (_, _) => Services.UiText.Current.PropertyChanged -= languageChanged;
        // The options that used to live only in the compact settings window.
        var app = (App)Application.Current;
        AppOptionsTab.Header = app.T("App options", "خيارات التطبيق");
        AppOptionsScroll.Content = new AppOptionsPanel(app) { Margin = (Thickness)FindResource("SettingsPageInset") };
        _preferences.Changed += Preferences_Changed;
        Closed += (_, _) =>
        {
            _preferences.Changed -= Preferences_Changed;
            EndTrying();
            if (_source is { IsDisposed: false }) _source.RemoveHook(WindowProc);
            RestoreGlassQuality();
            ThemeManager.SetSurfaceOpacity(_preferences.Current.SurfaceOpacity);
        };
        _widgetOrder = [];
        _hiddenWidgets = [];
        BuildStylePicker();
        PreviewHost.Child = _preview;
        AddRowHelp();
        LoadControls(_applied);
        InitWallpaperLibrary();
        ShowWallpaperRuntimeNote();
        var startup = _startup.Read();
        _startupEnabled = startup.Enabled;
        _startupAvailable = startup.Error is null;
        StartupToggle.IsEnabled = _startupAvailable;
        if (startup.Error is not null)
        {
            StartupToggle.ToolTip = startup.Error;
            System.Windows.Controls.ToolTipService.SetShowOnDisabled(StartupToggle, true);
        }
        StartupToggle.IsChecked = _startupEnabled;
        var errors = new[] { preferences.LoadError, startup.Error }.OfType<string>();
        var message = string.Join(" ", errors.Select(UiText.LocalizeError));
        if (message.Length > 0) ShowResult(message, error: true);
        var workArea = SystemParameters.WorkArea;
        MinHeight = Math.Min(MinHeight, workArea.Height);
        MinWidth = Math.Min(MinWidth, workArea.Width);
        Height = Math.Min(Height, workArea.Height);
        Width = Math.Min(Width, workArea.Width);
        AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(PreferenceEdited));
        AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(PreferenceEdited));
        _initializing = false;
        // The look (dark or light, and the theme) changes the dock at once, without Apply: one tap shows it on the
        // real dock, which is how a theme is judged.
        HookStyleChoices();
        DarkTheme.Checked += (_, _) => SaveLook(_preferences.Current with { Theme = AppTheme.Dark }, _applied with { Theme = AppTheme.Dark });
        LightTheme.Checked += (_, _) => SaveLook(_preferences.Current with { Theme = AppTheme.Light }, _applied with { Theme = AppTheme.Light });
        UpdateApplyState();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _source?.AddHook(WindowProc);
        _sourceReady = true;
        UpdateBackdrop();
    }

    private nint WindowProc(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != 0x0024 || lParam == 0) return 0; // WM_GETMINMAXINFO
        var monitor = MonitorFromWindow(window, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !GetMonitorInfo(monitor, ref info))
        {
            Trace.TraceWarning("Settings monitor work area unavailable: {0}", Marshal.GetLastWin32Error());
            return 0;
        }
        var sizing = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        sizing.MaxPosition = new NativePoint(info.Work.Left - info.Monitor.Left, info.Work.Top - info.Monitor.Top);
        sizing.MaxSize = new NativePoint(info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
        var dpi = GetDpiForWindow(window);
        var scale = dpi > 0 ? dpi / 96d : 1;
        sizing.MinTrackSize = new NativePoint((int)Math.Ceiling(MinWidth * scale), (int)Math.Ceiling(MinHeight * scale));
        Marshal.StructureToPtr(sizing, lParam, false);
        handled = true;
        return 0;
    }

    /// <summary>Puts the saved settings into the controls; what they show becomes the baseline for edits.</summary>
    private void LoadControls(DockSettings settings)
    {
        var wasInitializing = _initializing;
        _initializing = true;
        DarkTheme.IsChecked = settings.Theme == AppTheme.Dark;
        LightTheme.IsChecked = settings.Theme == AppTheme.Light;
        SelectLanguage(settings.Language);
        LeftPosition.IsChecked = settings.Position == DockPosition.Left;
        CenterPosition.IsChecked = settings.Position == DockPosition.Center;
        RightPosition.IsChecked = settings.Position == DockPosition.Right;
        EdgeBottom.IsChecked = settings.Edge == DockEdge.Bottom;
        EdgeTop.IsChecked = settings.Edge == DockEdge.Top;
        EdgeLeft.IsChecked = settings.Edge == DockEdge.Left;
        EdgeRight.IsChecked = settings.Edge == DockEdge.Right;
        WidgetsTop.IsChecked = settings.WidgetPlacement == WidgetPlacement.TopBar;
        WidgetsDockLeft.IsChecked = settings.WidgetPlacement == WidgetPlacement.DockLeft;
        WidgetsDockRight.IsChecked = settings.WidgetPlacement == WidgetPlacement.DockRight;
        RunningAppsPlacementBox.SelectedIndex = Enum.IsDefined(settings.RunningAppsPlacement) ? (int)settings.RunningAppsPlacement : 0;
        AnimationsToggle.IsChecked = settings.AnimationsEnabled;
        BatterySaverToggle.IsChecked = settings.BatterySaver;
        LyricsToggle.IsChecked = settings.ShowLyrics;
        ThemeBySunToggle.IsChecked = settings.ThemeBySun;
        ScreenTextHotkeyToggle.IsChecked = settings.ScreenTextHotkey;
        BluetoothToastToggle.IsChecked = settings.BluetoothToast;
        AccentFromWallpaperToggle.IsChecked = settings.AccentFromWallpaper;
        MusicTintToggle.IsChecked = settings.MusicTint;
        QuickStripToggle.IsChecked = settings.QuickSearchStrip;
        ModernAppIconsToggle.IsChecked = settings.ModernAppIcons;
        MacIconPackToggle.IsChecked = settings.MacIconPack;
        ShowSunStatus();
        PrayerAzanToggle.IsChecked = settings.PrayerAzan;
        var skipped = Dockhaven.Services.PrayerReminder.Skipped(settings.PrayerSkip);
        foreach (var (name, box) in PrayerBoxes()) box.IsChecked = !skipped.Contains(name);
        LiveWallpaperToggle.IsChecked = settings.LiveWallpaper;
        _pendingWallpaper = null;
        ShowWallpaperName(settings.LiveWallpaperPath);
        ShowDesktopWallpaper(settings);
        ShowWorkspaces(settings);
        ShowPlugins(settings);
        ShowHotCorners();
        ShowLowBattery();
        ShowRadial();
        ShowProfiles();
        ShowMcp();
        ShowAskAi();
        ShowLens();
        BatterySaverAutoToggle.IsChecked = settings.BatterySaverAuto;
        DockhavenStartChoice.IsChecked = !settings.UseWindowsStart;
        WindowsStartChoice.IsChecked = settings.UseWindowsStart;
        RecentStartToggle.IsChecked = settings.ShowRecentStartApps;
        PopulateEffectPicker(DockEffectPicker, settings.DockEffect, _ => PreferenceEdited(this, new RoutedEventArgs()));
        DesktopFilterToggle.IsChecked = settings.CurrentDesktopOnly;
        _pendingIcons = null;
        DropOnItemsToggle.IsChecked = settings.DropOnDockItems;
        GenieToggle.IsChecked = settings.GenieEffectEnabled;
        CloseAnimationToggle.IsChecked = settings.CloseAnimation;
        PreviewsToggle.IsChecked = settings.PreviewsEnabled;
        DockGlassToggle.IsChecked = settings.DockGlass;
        LiveGlassToggle.IsChecked = settings.LiveDockGlass;
        BadgesToggle.IsChecked = settings.NotificationBadgesEnabled;
        DockHudToggle.IsChecked = settings.DockHud;
        AiUsageToggle.IsChecked = settings.AiUsageAccess;
        AltTabToggle.IsChecked = settings.AltTabSwitcher;
        AltTabStyleBox.SelectedIndex = Math.Max(0, Array.FindIndex(AltTabStyleBox.Items.OfType<System.Windows.Controls.ComboBoxItem>().ToArray(), i => (string)i.Tag == settings.AltTabStyle));
        AutoHideDisabled.IsChecked = settings.AutoHide == AutoHideMode.Disabled;
        AutoHideSmart.IsChecked = settings.AutoHide == AutoHideMode.Smart;
        AutoHideAlways.IsChecked = settings.AutoHide == AutoHideMode.Always;
        OpacitySlider.Value = settings.SurfaceOpacity * 100;
        LoadGlassQuality(settings);
        _shownWebKeywords = WebKeywordsBox.Text = WebSearchKeywords.ToLines(WebSearchKeywords.Clean(settings.WebKeywords));
        MagnifyToggle.IsChecked = settings.Magnify;
        MagnifySlider.Value = Math.Clamp(settings.MagnifyScale, 1.1, 2.2) * 100;
        var style = ThemeStyles.Find(settings.Style).Id;
        foreach (var choice in StylePicker.Children.OfType<System.Windows.Controls.RadioButton>())
            choice.IsChecked = (string)choice.Tag == style;
        UpdateThemeButtons();
        var widgets = settings.WidgetOptions;
        _widgetOrder.Clear();
        _widgetOrder.AddRange(widgets.EffectiveOrder);
        _hiddenWidgets.Clear();
        _hiddenWidgets.UnionWith(widgets.Hidden ?? []);
        WeatherCityBox.Text = widgets.WeatherCity;
        CalendarFeedBox.Text = widgets.CalendarFeedUrl ?? "";
        SecondsToggle.IsChecked = widgets.ShowSeconds;
        BuildWidgetList();
        UpdateOpacityLabel();
        UpdateGenieAvailability();
        _initializing = wasInitializing;
        UpdatePreview();
    }

    /// <summary>The genie effect needs animations: without them its switch would be on but do nothing.</summary>
    private void UpdateGenieAvailability()
    {
        GenieToggle.IsEnabled = AnimationsToggle.IsChecked == true;
        CloseAnimationToggle.IsEnabled = AnimationsToggle.IsChecked == true && GenieToggle.IsChecked == true;
        // The magnification is an animation too; its size only matters while it is on.
        MagnifyToggle.IsEnabled = AnimationsToggle.IsChecked == true;
        MagnifyScalePanel.IsEnabled = MagnifyToggle.IsChecked == true && MagnifyToggle.IsEnabled;
        MagnifyScalePanel.Opacity = MagnifyScalePanel.IsEnabled ? 1 : 0.45;
        MagnifyValue.Text = UiText.Percent(MagnifySlider.Value);
        // A gentle note, not a dialog: what the magnification costs, and that it stutters while low-memory mode is on.
        var magnifyOn = MagnifyToggle.IsChecked == true && MagnifyToggle.IsEnabled;
        MagnifyNote.Visibility = magnifyOn ? Visibility.Visible : Visibility.Collapsed;
        MagnifyNoteText.Text = UiText.Get("MagnifyNote");
    }

    /// <summary>The dock picture follows the controls (not the saved settings) on every edit.</summary>
    private void UpdatePreview(bool showMagnify = false)
    {
        var settings = ReadSelection();
        _preview.Show(settings, settings.WidgetOptions.VisibleWidgets.Count(), showMagnify);
    }

    /// <summary>
    /// Each switch row shows what it does under its name (the same words screen readers get), so nothing has to be
    /// found out by trying.
    /// </summary>
    private void AddRowHelp()
    {
        foreach (var row in FindLogicalChildren<System.Windows.Controls.DockPanel>(this).ToList())
        {
            var toggle = row.Children.OfType<System.Windows.Controls.CheckBox>().FirstOrDefault();
            var label = row.Children.OfType<System.Windows.Controls.TextBlock>().FirstOrDefault();
            if (toggle is null || label is null) continue;
            var binding = System.Windows.Data.BindingOperations.GetBindingBase(toggle, System.Windows.Automation.AutomationProperties.HelpTextProperty);
            var text = System.Windows.Automation.AutomationProperties.GetHelpText(toggle);
            if (binding is null && string.IsNullOrWhiteSpace(text)) continue;
            var help = new System.Windows.Controls.TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 16, 0) };
            help.SetResourceReference(ForegroundProperty, "TextSecondary");
            if (binding is not null) help.SetBinding(System.Windows.Controls.TextBlock.TextProperty, binding);
            else help.Text = text;
            var index = row.Children.IndexOf(label);
            row.Children.Remove(label);
            var stack = new System.Windows.Controls.StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(label);
            stack.Children.Add(help);
            row.Children.Insert(index, stack);
        }
    }

    private static IEnumerable<T> FindLogicalChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var nested in FindLogicalChildren<T>(child)) yield return nested;
        }
    }

    private void Preferences_Changed(object? sender, EventArgs e)
    {
        if (_reapplying) return;
        if (_applied.Language != _preferences.Current.Language)
        {
            foreach (var choice in StylePicker.Children.OfType<System.Windows.Controls.RadioButton>())
            {
                var name = ThemeStyles.Find((string)choice.Tag).Name;
                if (choice.Content is System.Windows.Controls.StackPanel { Children: [_, System.Windows.Controls.TextBlock label] })
                    label.Text = name;
                System.Windows.Automation.AutomationProperties.SetName(choice, name);
            }
        }
        // Changed elsewhere (dock menu, edit mode, another profile): show it here too unless the user is
        // in the middle of editing; then only the fields they edit are written back on Apply.
        if (!HasEdits())
        {
            _applied = _preferences.Current;
            LoadControls(_applied);
            UpdateApplyState();
        }
        ThemeManager.SetSurfaceOpacity(Math.Round(OpacitySlider.Value) / 100);
        UpdateOpacityLabel();
        UpdateBackdrop();
    }

    private void UpdateBackdrop()
    {
        if (!_sourceReady) return;
        var glass = SettingsBackdrop.TryEnable(this, ThemeManager.CurrentTheme);
        SettingsFrame.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, glass ? "SettingsGlassMaterial" : "SettingsBackground");
        if (glass)
        {
            WindowChrome.GetWindowChrome(this).GlassFrameThickness = new Thickness(-1);
            SettingsFrame.ClearValue(System.Windows.Controls.Border.CornerRadiusProperty);
        }
        else
        {
            WindowChrome.GetWindowChrome(this).GlassFrameThickness = new Thickness(0);
            SettingsFrame.CornerRadius = new CornerRadius(0);
        }
    }

    /// <summary>
    /// The saved settings with this window's edits on top: only fields the user changed here (compared with
    /// what the window showed) are taken from the controls, so changes made elsewhere meanwhile are kept.
    /// </summary>
    private DockSettings ReadSelection()
    {
        var now = _preferences.Current;
        var shown = _applied;
        static T Pick<T>(T control, T wasShown, T saved) => EqualityComparer<T>.Default.Equals(control, wasShown) ? saved : control;
        var widgets = now.WidgetOptions;
        var shownWidgets = shown.WidgetOptions;
        var city = string.IsNullOrWhiteSpace(WeatherCityBox.Text) ? "İstanbul" : WeatherCityBox.Text.Trim();
        var feed = string.IsNullOrWhiteSpace(CalendarFeedBox.Text) ? null : CalendarFeedBox.Text.Trim();
        return now with
        {
            Theme = Pick(LightTheme.IsChecked == true ? AppTheme.Light : AppTheme.Dark, shown.Theme, now.Theme),
            Language = Pick(LanguageGrid.Children.OfType<System.Windows.Controls.RadioButton>().FirstOrDefault(r => r.IsChecked == true && r.Tag is AppLanguage)?.Tag as AppLanguage? ?? AppLanguage.English, shown.Language, now.Language),
            Position = Pick(RightPosition.IsChecked == true ? DockPosition.Right : CenterPosition.IsChecked == true ? DockPosition.Center : DockPosition.Left, shown.Position, now.Position),
            Edge = Pick(EdgeTop.IsChecked == true ? DockEdge.Top : EdgeLeft.IsChecked == true ? DockEdge.Left : EdgeRight.IsChecked == true ? DockEdge.Right : DockEdge.Bottom, shown.Edge, now.Edge),
            WidgetPlacement = Pick(WidgetsDockLeft.IsChecked == true ? WidgetPlacement.DockLeft : WidgetsDockRight.IsChecked == true ? WidgetPlacement.DockRight : WidgetPlacement.TopBar, shown.WidgetPlacement, now.WidgetPlacement),
            RunningAppsPlacement = Pick((RunningAppsPlacement)Math.Max(0, RunningAppsPlacementBox.SelectedIndex), shown.RunningAppsPlacement, now.RunningAppsPlacement),
            AnimationsEnabled = Pick(AnimationsToggle.IsChecked == true, shown.AnimationsEnabled, now.AnimationsEnabled),
            PrayerAzan = Pick(PrayerAzanToggle.IsChecked == true, shown.PrayerAzan, now.PrayerAzan),
            PrayerSkip = Pick(ReadPrayerSkip(), shown.PrayerSkip, now.PrayerSkip),
            LiveWallpaper = Pick(LiveWallpaperToggle.IsChecked == true, shown.LiveWallpaper, now.LiveWallpaper),
            LiveWallpaperPath = _pendingWallpaper ?? now.LiveWallpaperPath,
            ShowLyrics = Pick(LyricsToggle.IsChecked == true, shown.ShowLyrics, now.ShowLyrics),
            ThemeBySun = Pick(ThemeBySunToggle.IsChecked == true, shown.ThemeBySun, now.ThemeBySun),
            ScreenTextHotkey = Pick(ScreenTextHotkeyToggle.IsChecked == true, shown.ScreenTextHotkey, now.ScreenTextHotkey),
            BluetoothToast = Pick(BluetoothToastToggle.IsChecked == true, shown.BluetoothToast, now.BluetoothToast),
            ModernAppIcons = Pick(ModernAppIconsToggle.IsChecked == true, shown.ModernAppIcons, now.ModernAppIcons),
            MacIconPack = Pick(MacIconPackToggle.IsChecked == true, shown.MacIconPack, now.MacIconPack),
            AccentFromWallpaper = Pick(AccentFromWallpaperToggle.IsChecked == true, shown.AccentFromWallpaper, now.AccentFromWallpaper),
            MusicTint = Pick(MusicTintToggle.IsChecked == true, shown.MusicTint, now.MusicTint),
            QuickSearchStrip = Pick(QuickStripToggle.IsChecked == true, shown.QuickSearchStrip, now.QuickSearchStrip),
            BatterySaver = Pick(BatterySaverToggle.IsChecked == true, shown.BatterySaver, now.BatterySaver),
            BatterySaverAuto = Pick(BatterySaverAutoToggle.IsChecked == true, shown.BatterySaverAuto, now.BatterySaverAuto),
            UseWindowsStart = Pick(WindowsStartChoice.IsChecked == true, shown.UseWindowsStart, now.UseWindowsStart),
            ShowRecentStartApps = Pick(RecentStartToggle.IsChecked == true, shown.ShowRecentStartApps, now.ShowRecentStartApps),
            DockEffect = Pick(ReadEffects(DockEffectPicker), EffectsLayer.SaveKinds(EffectsLayer.ReadKinds(shown.DockEffect)), now.DockEffect),
            CurrentDesktopOnly = Pick(DesktopFilterToggle.IsChecked == true, shown.CurrentDesktopOnly, now.CurrentDesktopOnly),
            CustomIcons = _pendingIcons ?? now.CustomIcons,
            DropOnDockItems = Pick(DropOnItemsToggle.IsChecked == true, shown.DropOnDockItems, now.DropOnDockItems),
            GenieEffectEnabled = Pick(GenieToggle.IsChecked == true, shown.GenieEffectEnabled, now.GenieEffectEnabled),
            CloseAnimation = Pick(CloseAnimationToggle.IsChecked == true, shown.CloseAnimation, now.CloseAnimation),
            PreviewsEnabled = Pick(PreviewsToggle.IsChecked == true, shown.PreviewsEnabled, now.PreviewsEnabled),
            LiveDockGlass = Pick(LiveGlassToggle.IsChecked == true, shown.LiveDockGlass, now.LiveDockGlass),
            DockGlass = Pick(DockGlassToggle.IsChecked == true, shown.DockGlass, now.DockGlass),
            NotificationBadgesEnabled = Pick(BadgesToggle.IsChecked == true, shown.NotificationBadgesEnabled, now.NotificationBadgesEnabled),
            DockHud = Pick(DockHudToggle.IsChecked == true, shown.DockHud, now.DockHud),
            AiUsageAccess = Pick(AiUsageToggle.IsChecked == true, shown.AiUsageAccess, now.AiUsageAccess),
            AltTabSwitcher = Pick(AltTabToggle.IsChecked == true, shown.AltTabSwitcher, now.AltTabSwitcher),
            AltTabStyle = Pick((string)((System.Windows.Controls.ComboBoxItem)AltTabStyleBox.SelectedItem).Tag, shown.AltTabStyle, now.AltTabStyle),
            LowMemory = false,
            AutoHide = Pick(AutoHideAlways.IsChecked == true ? AutoHideMode.Always : AutoHideSmart.IsChecked == true ? AutoHideMode.Smart : AutoHideMode.Disabled, shown.AutoHide, now.AutoHide),
            Style = Pick(SelectedStyle(), ThemeStyles.Find(shown.Style).Id, now.Style),
            SurfaceOpacity = Pick(Math.Round(OpacitySlider.Value) / 100, Math.Round(shown.SurfaceOpacity * 100) / 100, now.SurfaceOpacity),
            Magnify = Pick(MagnifyToggle.IsChecked == true, shown.Magnify, now.Magnify),
            GlassQuality = Pick(Math.Max(0, GlassQualityBox.SelectedIndex), shown.GlassQuality, now.GlassQuality),
            // Only taken from the box when the user typed in it; otherwise what is saved (even "never changed") stays.
            WebKeywords = WebKeywordsBox.Text == _shownWebKeywords ? now.WebKeywords : WebSearchKeywords.ParseLines(WebKeywordsBox.Text, out _).ToList(),
            MagnifyScale = Pick(Math.Round(MagnifySlider.Value) / 100, Math.Round(Math.Clamp(shown.MagnifyScale, 1.1, 2.2) * 100) / 100, now.MagnifyScale),
            // Keep the fields this window does not edit (profiles, to-dos, colors, shelf…).
            Widgets = KeepUnset(now.Widgets, widgets, widgets with
            {
                Order = _widgetOrder.SequenceEqual(shownWidgets.EffectiveOrder) ? widgets.Order : _widgetOrder.ToList(),
                Hidden = _hiddenWidgets.SetEquals(shownWidgets.Hidden ?? []) ? widgets.Hidden : _hiddenWidgets.OrderBy(id => id, StringComparer.Ordinal).ToList(),
                WeatherCity = Pick(city, shownWidgets.WeatherCity, widgets.WeatherCity),
                CalendarFeedUrl = Pick(feed, shownWidgets.CalendarFeedUrl, widgets.CalendarFeedUrl),
                ShowSeconds = Pick(SecondsToggle.IsChecked == true, shownWidgets.ShowSeconds, widgets.ShowSeconds),
            })
        };
    }

    /// <summary>Unset widget settings stay unset while nothing in them was edited.</summary>
    private static WidgetSettings? KeepUnset(WidgetSettings? saved, WidgetSettings defaults, WidgetSettings edited) =>
        saved is null && edited == defaults ? null : edited;

    private void BuildWidgetList()
    {
        WidgetList.Children.Clear();
        ExtraWidgets.Children.Clear();
        for (var index = 0; index < _widgetOrder.Count; index++)
        {
            var id = _widgetOrder[index];
            var position = index;
            var row = new System.Windows.Controls.Border();
            row.SetResourceReference(StyleProperty, "SettingsRow");
            var panel = new System.Windows.Controls.DockPanel();

            var actions = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Controls.DockPanel.SetDock(actions, System.Windows.Controls.Dock.Right);
            actions.Children.Add(OrderButton("M18 15l-6-6-6 6", UiText.Get("MoveUp"), position > 0, () => MoveWidget(position, -1)));
            actions.Children.Add(OrderButton("M6 9l6 6 6-6", UiText.Get("MoveDown"), position < _widgetOrder.Count - 1, () => MoveWidget(position, 1)));
            var toggle = new System.Windows.Controls.CheckBox { IsChecked = !_hiddenWidgets.Contains(id) };
            toggle.SetResourceReference(StyleProperty, "SettingsSwitch");
            System.Windows.Automation.AutomationProperties.SetName(toggle, UiText.Get("Widget_" + id));
            toggle.Checked += (_, _) => _hiddenWidgets.Remove(id);
            toggle.Unchecked += (_, _) => _hiddenWidgets.Add(id);
            actions.Children.Add(toggle);
            panel.Children.Add(actions);

            var text = new System.Windows.Controls.StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new System.Windows.Controls.TextBlock { Text = UiText.Get("Widget_" + id), FontWeight = FontWeights.SemiBold });
            var description = new System.Windows.Controls.TextBlock { Text = UiText.Get("WidgetDescription_" + id), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 12, 0) };
            description.SetResourceReference(ForegroundProperty, "TextSecondary");
            text.Children.Add(description);
            panel.Children.Add(text);
            row.Child = panel;
            (WidgetIds.DockExtras.Contains(id) ? ExtraWidgets : WidgetList).Children.Add(row);
        }
    }

    private System.Windows.Controls.Button OrderButton(string geometry, string label, bool enabled, Action move)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = System.Windows.Media.Geometry.Parse(geometry),
            Width = 12, Height = 12, Stretch = System.Windows.Media.Stretch.Uniform, StrokeThickness = 2,
            StrokeStartLineCap = System.Windows.Media.PenLineCap.Round, StrokeEndLineCap = System.Windows.Media.PenLineCap.Round,
            StrokeLineJoin = System.Windows.Media.PenLineJoin.Round
        };
        path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextPrimary");
        var button = new System.Windows.Controls.Button { Content = path, IsEnabled = enabled, ToolTip = label };
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        button.SetResourceReference(StyleProperty, "SettingsOrderButton");
        button.Click += (_, _) => move();
        return button;
    }

    private void MoveWidget(int index, int delta)
    {
        var target = index + delta;
        if (target < 0 || target >= _widgetOrder.Count) return;
        (_widgetOrder[index], _widgetOrder[target]) = (_widgetOrder[target], _widgetOrder[index]);
        BuildWidgetList();
        PreferenceEdited(this, new RoutedEventArgs());
    }

    private void WidgetText_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e) => PreferenceEdited(sender, e);

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        var startupChanged = _startupAvailable && StartupToggle.IsChecked != _startupEnabled;
        if (startupChanged && _startup.SetEnabled(StartupToggle.IsChecked == true) is { } startupError)
        {
            ShowResult(startupError, error: true);
            return;
        }
        var settings = ReadSelection();
        if (_preferences.Save(settings) is { } error)
        {
            error = UiText.LocalizeError(error);
            if (startupChanged && _startup.SetEnabled(_startupEnabled) is not null)
                error += " " + UiText.Get("StartupRestoreError");
            ShowResult(error, error: true);
            return;
        }
        _applied = settings;
        // One switch for the azan: the pop-up reminder and the voice go on and off together.
        var azan = settings.PrayerAzan;
        var app = (App)Application.Current;
        if (app.Prefs.PrayerReminder != azan || app.Prefs.PrayerSound != azan)
            app.Change(() => app.Prefs.PrayerReminder = app.Prefs.PrayerSound = azan);
        _pendingIcons = null;
        _pendingWallpaper = null;
        _startupEnabled = StartupToggle.IsChecked == true;
        ShowResult(UiText.Get("SettingsSaved"), error: false);
        UpdateApplyState();
    }

    private void ShowResult(string message, bool error)
    {
        SaveStatus.Text = UiText.LocalizeError(message);
        SaveStatus.Visibility = Visibility.Visible;
        SaveStatus.SetResourceReference(ForegroundProperty, error ? "DangerText" : "TextSecondary");
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_closingApplication || Application.Current.Dispatcher.HasShutdownStarted) return;
        if (!HasEdits()) return;
        e.Cancel = MessageBox.Show(this, UiText.Get("DiscardChanges"), UiText.Get("DiscardTitle"),
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes;
    }

    /// <summary>One chip per look: a tiny dock in its colours (its strip, its edge, four app squares) and its name.</summary>
    private void BuildStylePicker()
    {
        foreach (var look in ThemeStyles.Available)
        {
            var dots = MiniDock(look);
            var content = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            content.Children.Add(dots);
            content.Children.Add(new System.Windows.Controls.TextBlock { Text = look.Name, VerticalAlignment = VerticalAlignment.Center });
            var choice = new System.Windows.Controls.RadioButton { GroupName = "LookStyle", Content = content, Tag = look.Id, Margin = new Thickness(3, 0, 3, 6), Padding = new Thickness(9, 7, 12, 7) };
            choice.SetResourceReference(StyleProperty, "SettingsChoice");
            System.Windows.Automation.AutomationProperties.SetName(choice, look.Name);
            StylePicker.Children.Add(choice);
        }
    }

    private void ShuffleTheme_Click(object sender, RoutedEventArgs e)
    {
        var alternatives = StylePicker.Children.OfType<System.Windows.Controls.RadioButton>()
            .Where(choice => choice.IsChecked != true).ToArray();
        alternatives[Random.Shared.Next(alternatives.Length)].IsChecked = true;
    }

    private static System.Windows.Controls.Border MiniDock(ThemeStyle look)
    {
        static System.Windows.Media.Color C(string hex) => (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        static System.Windows.Media.Brush Solid(string hex) => new System.Windows.Media.SolidColorBrush(C(hex));
        var glass = look.Id == ThemeStyles.Glass;
        // Glass: a grey frost with a light rim, as the dock shows it.
        var (top, bottom, edge) = glass ? ("#FF6A7079", "#FF464B52", "#66FFFFFF") : (look.DockTop, look.DockBottom, look.Edge);
        var row = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var hex in look.Swatch.Append(glass ? "#FFFF6B8B" : look.Accent).Take(4))
            row.Children.Add(new System.Windows.Controls.Border
            {
                Width = 8, Height = 8, CornerRadius = new CornerRadius(2.2), Margin = new Thickness(1.5, 0, 1.5, 0),
                Background = Solid(hex),
                BorderBrush = Solid(look.Base == Models.AppTheme.Light && !glass ? "#22000000" : "#00000000"),
                BorderThickness = new Thickness(0.6)
            });
        return new System.Windows.Controls.Border
        {
            CornerRadius = new CornerRadius(5.5),
            Padding = new Thickness(3.5, 4, 3.5, 4),
            Margin = new Thickness(0, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new System.Windows.Media.LinearGradientBrush(C(top), C(bottom), 90),
            BorderBrush = Solid(edge),
            BorderThickness = new Thickness(1),
            Child = row
        };
    }

    private void SaveLook(DockSettings saved, DockSettings shown)
    {
        if (_initializing || saved == _preferences.Current) return;
        _applied = shown; // what this window shows as saved, so the look no longer counts as an unapplied edit
        if (_preferences.Save(saved) is { } error)
        {
            ShowResult(UiText.LocalizeError(error), error: true);
            return;
        }
        UpdateApplyState();
    }

    private string SelectedStyle() =>
        StylePicker.Children.OfType<System.Windows.Controls.RadioButton>().FirstOrDefault(c => c.IsChecked == true)?.Tag as string ?? ThemeStyles.Glass;

    private bool HasEdits()
    {
        // Unedited fields come from the saved settings, so anything changed elsewhere never counts as an edit here.
        // (Lists are reused when unedited, so record equality is exact.)
        return ReadSelection() != _preferences.Current
            || (_startupAvailable && StartupToggle.IsChecked != _startupEnabled);
    }

    /// <summary>Chooses a language in the list (it is applied with Apply, like every other option).</summary>
    internal void SelectLanguage(AppLanguage language)
    {
        foreach (var radio in LanguageGrid.Children.OfType<System.Windows.Controls.RadioButton>())
            radio.IsChecked = radio.Tag is AppLanguage tag && tag == language;
    }

    private void LanguageSearch_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        var shown = 0;
        foreach (var radio in LanguageGrid.Children.OfType<System.Windows.Controls.RadioButton>())
        {
            var match = radio.Tag is AppLanguage tag && LanguageSearch.Matches(UiText.Languages[tag], LanguageSearchBox.Text);
            radio.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            if (match) shown++;
        }
        LanguageNone.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // The list scrolls itself; at its top or bottom the wheel goes on to the page.
    private void LanguageScroll_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        var atEnd = e.Delta > 0 ? LanguageScroll.VerticalOffset <= 0 : LanguageScroll.VerticalOffset >= LanguageScroll.ScrollableHeight;
        if (!atEnd) return;
        e.Handled = true;
        var wheel = new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = sender };
        ((UIElement)LanguageScroll.Parent).RaiseEvent(wheel);
    }

    private void PreferenceEdited(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        UpdateGenieAvailability();
        SaveStatus.Visibility = Visibility.Collapsed;
        UpdateApplyState();
        UpdatePreview(showMagnify: ReferenceEquals(e.OriginalSource, MagnifyToggle) && MagnifyToggle.IsChecked == true);
    }

    private void MagnifySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        UpdateGenieAvailability();
        SaveStatus.Visibility = Visibility.Collapsed;
        UpdateApplyState();
        UpdatePreview(showMagnify: true);
    }

    private void UpdateApplyState() => ApplyButton.IsEnabled = HasEdits() || _preferences.LoadError is not null;

    private void UpdateOpacityLabel() => OpacityValue.Text = UiText.Percent(OpacitySlider.Value);

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing) return;
        UpdateOpacityLabel();
        ThemeManager.SetSurfaceOpacity(Math.Round(e.NewValue) / 100);
        PreferenceEdited(sender, e);
    }

    private string? _pendingWallpaper;
    private string _shownWebKeywords = "";

    /// <summary>Says which city the sun is read for, and when it rises and sets there (in this PC's time).</summary>
    private void ShowSunStatus()
    {
        var place = (System.Windows.Application.Current as App)?.Prefs.PrayerLocation;
        if (place is null) { ThemeBySunStatus.Text = UiText.Get("ThemeBySunNoCity"); return; }
        var now = DateTime.UtcNow;
        var daylight = SunTimes.IsDaylight(now, place.Latitude, place.Longitude);
        var first = SunTimes.NextChange(now, place.Latitude, place.Longitude);
        var second = first is { } at ? SunTimes.NextChange(at.AddMinutes(1), place.Latitude, place.Longitude) : null;
        if (first is null || second is null) { ThemeBySunStatus.Text = UiText.Format("ThemeBySunPolar", place.Name); return; }
        var (rise, set) = daylight ? (second.Value, first.Value) : (first.Value, second.Value);
        var format = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern;
        ThemeBySunStatus.Text = UiText.Format("ThemeBySunStatus", place.Name,
            rise.ToLocalTime().ToString(format, System.Globalization.CultureInfo.CurrentCulture), set.ToLocalTime().ToString(format, System.Globalization.CultureInfo.CurrentCulture));
    }

    private void ThemeBySunCity_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.Application.Current is not App app || CityPicker.Pick(app, this) is not { } picked) return;
        // Same save as the prayer widget: the sun, the prayer times and the widget then all use one city.
        app.Change(() => { app.Prefs.PrayerCity = picked.Name; app.Prefs.PrayerCountry = picked.Country; app.Prefs.PrayerLocation = picked; });
        var features = app.FeaturePreferences;
        features.Save(features.Current with { Widgets = features.Current.WidgetOptions with { PrayerCity = picked.Name, PrayerCountry = picked.Country } });
        app.RefreshSunTheme();
        ShowSunStatus();
    }

    private void WebKeywordsBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        WebSearchKeywords.ParseLines(WebKeywordsBox.Text, out var problems);
        WebKeywordsProblem.Visibility = problems > 0 ? Visibility.Visible : Visibility.Collapsed;
        WebKeywordsProblem.Text = problems > 0 ? UiText.Plural("WebKeywordsProblem", problems) : "";
        PreferenceEdited(sender, e);
    }

    private (string Name, System.Windows.Controls.CheckBox Box)[] PrayerBoxes() =>
        [("Fajr", PrayFajrBox), ("Dhuhr", PrayDhuhrBox), ("Asr", PrayAsrBox), ("Maghrib", PrayMaghribBox), ("Isha", PrayIshaBox)];

    /// <summary>The prayers left unticked. All five unticked means none is left out (reminders for all).</summary>
    private string ReadPrayerSkip()
    {
        var skipped = PrayerBoxes().Where(p => p.Box.IsChecked != true).Select(p => p.Name).ToArray();
        return skipped.Length == 5 ? "" : string.Join(',', skipped);
    }

    private void Backup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Dockhaven settings (*.zip)|*.zip", FileName = $"Dockhaven settings {DateTime.Now:yyyy-MM-dd}.zip" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var count = SettingsBackup.Export(App.DataDirectory, dialog.FileName);
            ShowResult(UiText.Plural("BackupSaved", count), error: false);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException)
        {
            ShowResult(UiText.Get("BackupSaveFailed"), error: true);
        }
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Dockhaven settings (*.zip)|*.zip", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        if (MessageBox.Show(this, UiText.Get("BackupRestoreAsk"), "Dockhaven", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            SettingsBackup.Import(App.DataDirectory, dialog.FileName);
            ((App)Application.Current).Restart();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException or System.Text.Json.JsonException)
        {
            ShowResult(UiText.Get("BackupBad"), error: true);
        }
    }

    /// <summary>Says which virtual desktop this is and what plays on it.</summary>
    private void ShowDesktopWallpaper(DockSettings settings)
    {
        var id = VirtualDesktops.CurrentId();
        var which = VirtualDesktops.Read() is { } desktop ? UiText.Format("DesktopWallpaperWhich", desktop.Current, desktop.Count) : UiText.Get("DesktopWallpaperThis");
        var own = DesktopWallpapers.For(settings.DesktopWallpapers, id);
        DesktopWallpaperStatus.Text = id is null ? UiText.Get("DesktopWallpaperUnknown")
            : own is null ? UiText.Format("DesktopWallpaperNormal", which)
            : UiText.Format("DesktopWallpaperOwn", which, WallpaperKinds.SceneId(own) is { } scene ? UiText.Get("Scene_" + scene) : System.IO.Path.GetFileName(own));
        FillScenePicker(own);
        DesktopWallpaperChoose.IsEnabled = id is not null;
        DesktopWallpaperClear.IsEnabled = own is not null;
    }

    private void DesktopWallpaperChoose_Click(object sender, RoutedEventArgs e)
    {
        if (VirtualDesktops.CurrentId() is not { } id) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = UiText.Get("DesktopWallpaperChoose"),
            Filter = UiText.Get("DesktopWallpaperFilter") + "|" + WallpaperProbe.DialogFilter + ";*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif"
        };
        if (dialog.ShowDialog(this) != true) return;
        SaveDesktopWallpaper(id, dialog.FileName);
    }

    /// <summary>Fills the scene list once (names in the current language) and starts on the one this desktop already uses.</summary>
    private void FillScenePicker(string? current)
    {
        if (ScenePicker.Items.Count == 0)
            foreach (var id in Scenes.Ids) ScenePicker.Items.Add(new System.Windows.Controls.ComboBoxItem { Content = UiText.Get("Scene_" + id), Tag = id });
        ScenePicker.SelectedItem = ScenePicker.Items.OfType<System.Windows.Controls.ComboBoxItem>().FirstOrDefault(item => (string?)item.Tag == WallpaperKinds.SceneId(current)) ?? ScenePicker.Items[0];
        SceneUse.IsEnabled = VirtualDesktops.CurrentId() is not null;
    }

    private void SceneUse_Click(object sender, RoutedEventArgs e)
    {
        if (VirtualDesktops.CurrentId() is not { } id || ScenePicker.SelectedItem is not System.Windows.Controls.ComboBoxItem { Tag: string scene }) return;
        SaveDesktopWallpaper(id, WallpaperKinds.ScenePrefix + scene);
    }

    private void DesktopWallpaperClear_Click(object sender, RoutedEventArgs e)
    {
        if (VirtualDesktops.CurrentId() is { } id) SaveDesktopWallpaper(id, null);
    }

    /// <summary>Saved at once (like the look): this desktop's choice, or none to go back to the normal wallpaper rules.</summary>
    private void SaveDesktopWallpaper(string id, string? path)
    {
        var next = _preferences.Current with { DesktopWallpapers = DesktopWallpapers.With(_preferences.Current.DesktopWallpapers, id, path) };
        if (_preferences.Save(next) is { } error) { ShowResult(UiText.LocalizeError(error), error: true); return; }
        _applied = _applied with { DesktopWallpapers = _preferences.Current.DesktopWallpapers };
        ShowDesktopWallpaper(_preferences.Current);
        UpdateApplyState();
    }

    private void ShowWallpaperName(string path) =>
        LiveWallpaperName.Text = string.IsNullOrWhiteSpace(path) ? UiText.Get("LiveWallpaperNone") : System.IO.Path.GetFileName(path);

    /// <summary>Choosing a video adds it to the library and shows it on the main display at once.</summary>
    private async void LiveWallpaperChoose_Click(object sender, RoutedEventArgs e)
    {
        if (_wallpaperPanel is null) { ShowResult(UiText.Get("WpPanelMissing"), error: true); return; }
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = UiText.Get("LiveWallpaper"), Filter = UiText.Get("LiveWallpaperFilter") + "|" + WallpaperProbe.DialogFilter
        };
        if (dialog.ShowDialog(this) != true) return;
        await _wallpaperPanel.ImportAndUseOnMain(dialog.FileName);
    }

    /// <summary>The switch saves and applies at once, like every other choice on this page.</summary>
    private void LiveWallpaperToggle_Click(object sender, RoutedEventArgs e)
    {
        var on = LiveWallpaperToggle.IsChecked == true;
        if (!CommitWallpaper(settings => settings with { LiveWallpaper = on }))
            LiveWallpaperToggle.IsChecked = _preferences.Current.LiveWallpaper; // the write failed: show what is really saved
    }

    /// <summary>Without the WebView2 runtime the wallpaper can never start: say so on the page, with the way to fix it, instead of a switch that does nothing.</summary>
    private void ShowWallpaperRuntimeNote()
    {
        var missing = !LiveWallpaper.RuntimeInstalled;
        WallpaperRuntimeNote.Visibility = missing ? Visibility.Visible : Visibility.Collapsed;
        LiveWallpaperToggle.IsEnabled = LiveWallpaperChoose.IsEnabled = !missing;
    }

    private void WallpaperRuntimeDownload_Click(object sender, RoutedEventArgs e) => Widgets.Ui.Open(LiveWallpaper.RuntimeDownloadUrl);

    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    internal void SelectWidgetsTab() => SettingsTabs.SelectedItem = WidgetsTab;

    internal void CloseForShutdown()
    {
        _closingApplication = true;
        Close();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint(int x, int y) { public int X = x; public int Y = y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct MinMaxInfo { public NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);

}
