using System.Windows.Controls;
using System.Windows;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

public partial class SettingsWindow
{
    internal Func<IEnumerable<DockApp>>? DockApps { get; init; }
    private IReadOnlyDictionary<string, string>? _pendingIcons;

    private void InitEffectPicker()
    {
        foreach (var kind in EffectsLayer.Kinds.Prepend("off"))
        {
            var item = new ComboBoxItem { Tag = kind };
            var key = "DockEffect" + char.ToUpperInvariant(kind[0]) + kind[1..];
            item.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding($"[{key}]") { Source = UiText.Current });
            DockEffectPicker.Items.Add(item);
        }
        DockEffectPicker.SelectionChanged += (_, _) => ShowEffectPreview();
        StateChanged += (_, _) => ShowEffectPreview();
        SessionPause.Changed += EffectPreviewPause;
        PowerSaver.Changed += EffectPreviewPause;
        Closed += (_, _) => { SessionPause.Changed -= EffectPreviewPause; PowerSaver.Changed -= EffectPreviewPause; };
    }

    private void EffectPreviewPause() => Dispatcher.BeginInvoke(ShowEffectPreview);

    /// <summary>Plays the chosen effect under the picker. It draws only while that page is on the screen.</summary>
    private void ShowEffectPreview()
    {
        var kind = DockEffectPicker.SelectedValue as string;
        var allowed = AnimationPolicy.Allowed && !SessionPause.Paused && WindowState != WindowState.Minimized;
        DockEffectPreviewCard.Visibility = allowed && kind is not (null or "off") ? Visibility.Visible : Visibility.Collapsed;
        DockEffectPreview.SetKind(kind, allowed);
    }

    /// <summary>Fills a picker whose items are "<prefix><Name>" texts with the value as the item's Tag.</summary>
    private static void FillChoices(ComboBox picker, IEnumerable<string> values, string prefix)
    {
        foreach (var value in values)
        {
            var item = new ComboBoxItem { Tag = value };
            item.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding($"[{prefix}{char.ToUpperInvariant(value[0])}{value[1..]}]") { Source = UiText.Current });
            picker.Items.Add(item);
        }
    }

    private void InitChoicePickers()
    {
        FillChoices(OpenAnimationPicker, WindowEffects.All, "WinEff");
        FillChoices(CloseAnimationPicker, WindowEffects.All, "WinEff");
        FillChoices(PlayerLookPicker, PlayerLooks.All, "PlayerLook");
        FillChoices(ClockLookPicker, ClockLooks.All, "ClockLook");
        FillChoices(ClockFontPicker, ClockLooks.Fonts, "ClockFont");
        for (var i = 0; i < ClockLooks.Colors.Length; i++)
        {
            var item = new ComboBoxItem { Tag = ClockLooks.Colors[i] };
            item.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding($"[ClockColor{ClockLooks.ColorNames[i]}]") { Source = UiText.Current });
            ClockColorPicker.Items.Add(item);
        }
        string[] sizeNames = ["Small", "Normal", "Large"];
        for (var i = 0; i < ClockLooks.Sizes.Length; i++)
        {
            var item = new ComboBoxItem { Tag = ClockLooks.Sizes[i].ToString(System.Globalization.CultureInfo.InvariantCulture) };
            item.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding($"[ClockSize{sizeNames[i]}]") { Source = UiText.Current });
            ClockSizePicker.Items.Add(item);
        }
        var main = new ComboBoxItem { Tag = "" };
        main.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding("[StandbyDisplayMain]") { Source = UiText.Current });
        StandbyDisplayPicker.Items.Add(main);
        var screens = Displays.Read();
        foreach (var display in DisplayIdentity.Connected().Where(d => !d.Primary))
            StandbyDisplayPicker.Items.Add(new ComboBoxItem { Tag = screens.FirstOrDefault(d => d.Handle == display.Handle).Key ?? "", Content = display.Name });
    }

    private Widgets.ClockLookView? _clockPreview;
    private System.Windows.Threading.DispatcherTimer? _clockPreviewTimer;

    private int SelectedClockSize() => int.TryParse((string?)ClockSizePicker.SelectedValue, out var size) ? ClockLooks.CleanSize(size) : 100;

    private void ClockLookEdited(object sender, RoutedEventArgs e)
    {
        UpdateClockPreview();
        PreferenceEdited(sender, e);
    }

    /// <summary>The preview shows the look with the choices on screen (not yet applied); it ticks once a second only while a look is chosen.</summary>
    private void UpdateClockPreview()
    {
        var look = ClockLooks.Clean((string?)ClockLookPicker.SelectedValue);
        ClockPreviewHost.Visibility = look == "classic" ? Visibility.Collapsed : Visibility.Visible;
        ClockLookOptions.Visibility = look == "classic" ? Visibility.Collapsed : Visibility.Visible;
        if (look == "classic")
        {
            _clockPreviewTimer?.Stop();
            return;
        }
        _clockPreview ??= new Widgets.ClockLookView();
        if (_clockPreview.Parent is null) ClockPreviewHost.Child = _clockPreview;
        var options = new ClockLooks.Options(look, ClockLooks.CleanColor((string?)ClockColorPicker.SelectedValue), SelectedClockSize(),
            ClockLooks.CleanFont((string?)ClockFontPicker.SelectedValue), ClockShadowToggle.IsChecked == true, TimeFormatBox.SelectedIndex == 1, SecondsToggle.IsChecked == true);
        _clockPreview.Apply(options, DateTime.Now, animate: false);
        if (_clockPreviewTimer is null)
        {
            _clockPreviewTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _clockPreviewTimer.Tick += (_, _) => UpdateClockPreview();
            Closed += (_, _) => _clockPreviewTimer.Stop();
        }
        _clockPreviewTimer.Start();
    }

    private static string SelectedEffect(string? value) => EffectsLayer.ReadKinds(value).FirstOrDefault() ?? "off";

    private void InitTimeFormat()
    {
        var app = (App)Application.Current;
        TimeFormatBox.SelectedIndex = app.Prefs.Hour12 ? 1 : 0;
        TimeFormatBox.SelectionChanged += (_, _) =>
        {
            if (TimeFormatBox.SelectedIndex < 0) return;
            app.Change(() => app.Prefs.Hour12 = TimeFormatBox.SelectedIndex == 1);
            FillClockStyleExamples();
            UpdateClockPreview();
        };
        for (var i = 0; i < ClockLayout.StyleKeys.Length; i++) ClockStyleBox.Items.Add(new ComboBoxItem());
        ClockStyleBox.SelectedIndex = app.Prefs.ClockStyle;
        FillClockStyleExamples();
        ClockStyleBox.SelectionChanged += (_, _) =>
        {
            if (ClockStyleBox.SelectedIndex < 0) return;
            app.Change(() => app.Prefs.ClockStyle = ClockStyleBox.SelectedIndex);
            ClockCityRow.Visibility = ClockStyleBox.SelectedIndex == ClockLayout.Dual ? Visibility.Visible : Visibility.Collapsed;
        };
        ClockCityButton.Click += (_, _) => WorldCityDialog.Show(this, UiText.Get("ClockSecondCity"), () => [app.Prefs.ClockCity], keys =>
        {
            app.Change(() => app.Prefs.ClockCity = keys[0]);
            FillClockCity();
            FillClockStyleExamples();
        }, 1);
        WorldClocksButton.Click += (_, _) => WorldCityDialog.Show(this, UiText.Get("WorldClockSettingsRow"),
            () => Widgets.WorldClockWidget.Chosen(app.FeaturePreferences.Current.WidgetOptions),
            keys =>
            {
                var features = app.FeaturePreferences;
                features.Save(features.Current with { Widgets = features.Current.WidgetOptions with { WorldClocks = keys } });
            }, Widgets.WorldClockWidget.MaxCities);
        FillClockCity();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => FillClockStyleExamples();
        ClockStyleBox.DropDownOpened += (_, _) => { FillClockStyleExamples(); timer.Start(); };
        ClockStyleBox.DropDownClosed += (_, _) => timer.Stop();
        Closed += (_, _) => timer.Stop();
        SecondsToggle.Checked += (_, _) => { FillClockStyleExamples(); UpdateClockPreview(); };
        SecondsToggle.Unchecked += (_, _) => { FillClockStyleExamples(); UpdateClockPreview(); };
    }

    private void FillClockCity()
    {
        var city = WorldCities.Resolve(((App)Application.Current).Prefs.ClockCity)?.Name;
        ClockCityButton.Content = city;
        System.Windows.Automation.AutomationProperties.SetName(ClockCityButton, $"{UiText.Get("ClockSecondCity")}: {city}");
        ClockCityRow.Visibility = ClockStyleBox.SelectedIndex == ClockLayout.Dual ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Each clock style with an example drawn from the current time and format.</summary>
    private void FillClockStyleExamples()
    {
        var examples = ClockLayout.Examples(DateTime.Now, SecondsToggle.IsChecked == true);
        for (var i = 0; i < examples.Length; i++)
            ((ComboBoxItem)ClockStyleBox.Items[i]).Content = examples[i];
    }

    /// <summary>Version and update panel shown inline on the About tab.</summary>
    private void InitAbout()
    {
        var app = (App)Application.Current;
        string Text(string key) => Services.UiText.Get(key);
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 14) };
        header.Children.Add(new System.Windows.Controls.Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/Icons/app.png")),
            Width = 48, Height = 48, Margin = new Thickness(0, 0, 14, 0), FlowDirection = FlowDirection.LeftToRight
        });
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Dockhaven", FontSize = 26, FontWeight = FontWeights.SemiBold });
        AboutVersionText = new TextBlock { Text = AboutWindow.Version, Opacity = .8, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left };
        var edition = new TextBlock { Opacity = .7 };
        var versionRow = new StackPanel { Orientation = Orientation.Horizontal };
        versionRow.Children.Add(AboutVersionText);
        versionRow.Children.Add(edition);
        edition.Margin = new Thickness(10, 0, 10, 0);
        titles.Children.Add(versionRow);
        header.Children.Add(titles);
        var copy = new Button { Content = Text("AboutCopyVersion"), Padding = new Thickness(10, 3, 10, 3), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) };
        copy.Click += (_, _) => { try { Clipboard.SetText(AboutWindow.Version); } catch (System.Runtime.InteropServices.COMException) { } };
        header.Children.Add(copy);
        AboutPanel.Children.Add(header);

        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        var check = new Button { Content = Text("AboutCheckNow"), Padding = new Thickness(12, 5, 12, 5), HorizontalAlignment = HorizontalAlignment.Left };
        var setupLink = new TextBlock { Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        var repository = Services.ReleaseUpdate.Repository;
        var installed = Services.ReleaseUpdate.GetInstallScope(Environment.ProcessPath, out bool uncertain, out bool ambiguous) is not null;
        edition.Text = uncertain ? "" : Text(installed ? "AboutInstalled" : "AboutNotInstalled");
        check.IsEnabled = !uncertain;
        void Refresh()
        {
            var last = app.LastUpdateCheck is { } when ? "  " + string.Format(Text("AboutLastCheck"), when.ToString("g", System.Globalization.CultureInfo.CurrentCulture)) : "";
            status.Text = uncertain ? Text(ambiguous ? "AboutUpdateScopeConflict" : "AboutUpdateScopeUnknown") : app.AvailableUpdate is { } version
                ? string.Format(Text("AboutUpdateAvailable"), version) + last
                : app.LastUpdateCheck is null ? "" : Text("AboutUpToDate") + last;
            setupLink.Visibility = !installed && !uncertain && Services.ReleaseUpdate.IsRepository(repository) ? Visibility.Visible : Visibility.Collapsed;
        }
        AboutCheckButton = check;
        check.Click += async (_, _) =>
        {
            check.IsEnabled = false;
            check.Content = Text("AboutChecking");
            try { await app.CheckForUpdatesAsync(this); }
            finally { check.Content = Text("AboutCheckNow"); check.IsEnabled = true; Refresh(); }
        };
        AboutPanel.Children.Add(check);
        AboutPanel.Children.Add(status);
        if (Services.ReleaseUpdate.IsRepository(repository)) setupLink.Inlines.Add(Link(Text("AboutGetSetup"), $"https://github.com/{repository}/releases/latest"));
        AboutPanel.Children.Add(setupLink);
        if (_aboutChanged is not null) app.UpdateStateChanged -= _aboutChanged;
        _aboutChanged = () => Dispatcher.BeginInvoke(Refresh);
        app.UpdateStateChanged += _aboutChanged;
        Unloaded += (_, _) => app.UpdateStateChanged -= _aboutChanged;
        Refresh();

        var links = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
        if (Services.ReleaseUpdate.IsRepository(repository))
        {
            string root = $"https://github.com/{repository}";
            foreach (var (key, url) in new[]
            {
                ("AboutReleaseNotes", root + "/releases"), ("AboutGitHub", root), ("AboutLicense", root + "/blob/main/LICENSE"),
                ("AboutNotices", root + "/blob/main/THIRD_PARTY_NOTICES.md"), ("AboutPrivacy", root + "/blob/main/README.md#privacy-and-security")
            })
                links.Children.Add(new TextBlock { Margin = new Thickness(0, 0, 16, 6), Inlines = { Link(Text(key), url) } });
        }
        var report = new Button { Content = Text("AboutReport"), Padding = new Thickness(12, 5, 12, 5), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        report.Click += (_, _) => DiagnosticReport.Show(app, this);
        AboutPanel.Children.Add(links);
        AboutPanel.Children.Add(report);
        AboutPanel.Children.Add(new TextBlock
        {
            Text = "© 2026 Created by Abbas Abdulkareem - IT Engineer and Vibe Coder", FontWeight = FontWeights.SemiBold,
            FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 18, 0, 0), TextWrapping = TextWrapping.Wrap
        });
    }

    private Action? _aboutChanged;
    internal TextBlock AboutVersionText { get; private set; } = null!;
    internal Button AboutCheckButton { get; private set; } = null!;

    private static System.Windows.Documents.Hyperlink Link(string text, string url)
    {
        var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(text)) { NavigateUri = new Uri(url) };
        link.RequestNavigate += (_, e) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            e.Handled = true;
        };
        return link;
    }

    private void IconTarget_Opened(object? sender, EventArgs e)
    {
        var selected = IconTarget.SelectedValue;
        IconTarget.ItemsSource = (DockApps?.Invoke() ?? []).DistinctBy(app => app.ExecutablePath, StringComparer.OrdinalIgnoreCase)
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        IconTarget.SelectedValue = selected;
    }

    private void CustomIcons_Click(object sender, RoutedEventArgs e)
    {
        if (IconTarget.SelectedValue is not string target) return;
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = UiText.Get("ChooseDockIcon"),
            Filter = UiText.Get("DockIconFiles") + "|*.png;*.jpg;*.jpeg;*.ico;*.bmp;*.icns",
            CheckFileExists = true
        };
        if (picker.ShowDialog(this) != true) return;
        if (CustomDockIcons.Problem(picker.FileName) is { } problem)
        {
            ShowResult(UiText.Get(problem), error: true);
            return;
        }
        SetCustomIcon(target, picker.FileName);
    }

    private void ResetDockIcon_Click(object sender, RoutedEventArgs e)
    {
        if (IconTarget.SelectedValue is string target) SetCustomIcon(target, null);
    }

    private void SetCustomIcon(string target, string? path)
    {
        var previous = _pendingIcons ?? _preferences.Current.CustomIcons;
        if (CustomDockIcons.PathFor(previous, target) == path) return;
        _pendingIcons = WithIcon(previous, target, path);
        PreferenceEdited(this, new RoutedEventArgs());
    }
}
