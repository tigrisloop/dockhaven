using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Type a city (Arabic or English) and pick it from the list; same frosted glass as Settings.</summary>
internal sealed class CityPicker : Window
{
    private readonly TextBox _box = new() { Padding = new(8, 6, 8, 6), FontSize = 15 };
    private readonly ListBox _list = new() { MinHeight = 150, MaxHeight = 260, Margin = new(0, 10, 0, 0), Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new(0) };
    private readonly TextBlock _status = new() { Opacity = .7, Margin = new(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly bool _arabic;
    private readonly App _app;
    private CancellationTokenSource? _search;
    private CityResult? _chosen;

    private CityPicker(App app)
    {
        _app = app;
        _arabic = UiText.Current.FlowDirection == FlowDirection.RightToLeft;
        Title = app.T("Search for a city", "البحث عن مدينة");
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/Palettes/Dark.xaml", UriKind.Relative) });
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SettingsBackground");
        SetResourceReference(ForegroundProperty, "TextPrimary");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        SetBinding(FlowDirectionProperty, new System.Windows.Data.Binding(nameof(UiText.FlowDirection)) { Source = UiText.Current });
        SourceInitialized += (_, _) =>
        {
            if (SettingsBackdrop.TryEnable(this, Models.AppTheme.Dark) && Application.Current.Resources.Contains("SettingsGlassMaterial"))
                SetResourceReference(BackgroundProperty, "SettingsGlassMaterial");
        };

        AutomationProperties.SetName(_box, Title);
        AutomationProperties.SetName(_list, app.T("Matching places", "الأماكن المطابقة"));
        _status.Text = app.T("Type at least two letters. Arabic and English names both work.", "اكتب حرفين على الأقل. تعمل الأسماء العربية والإنجليزية.");
        _list.ItemContainerStyle = (Style?)TryFindResource("SettingsListItem");
        var panel = new StackPanel { Margin = new(22, 20, 22, 20) };
        panel.Children.Add(new TextBlock { Text = Title, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 12) });
        panel.Children.Add(_box);
        panel.Children.Add(_list);
        panel.Children.Add(_status);
        Content = panel;

        _debounce.Tick += (_, _) => { _debounce.Stop(); _ = SearchAsync(); };
        _box.TextChanged += (_, _) =>
        {
            _search?.Cancel();
            _list.Items.Clear();
            _debounce.Stop();
            if (_box.Text.Trim().Length >= 2)
            {
                _status.Text = app.T("Searching…", "جارٍ البحث…");
                _debounce.Start();
            }
            else _status.Text = app.T("Type at least two letters. Arabic and English names both work.", "اكتب حرفين على الأقل. تعمل الأسماء العربية والإنجليزية.");
        };
        _list.MouseDoubleClick += (_, _) => Accept();
        _list.KeyDown += (_, e) => { if (e.Key == Key.Enter) Accept(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { DialogResult = false; return; }
            if (e.Key == Key.Down && _box.IsKeyboardFocused && _list.Items.Count > 0) { _list.SelectedIndex = Math.Max(0, _list.SelectedIndex); (_list.ItemContainerGenerator.ContainerFromIndex(_list.SelectedIndex) as ListBoxItem)?.Focus(); e.Handled = true; }
            if (e.Key == Key.Enter && _box.IsKeyboardFocused) { Accept(); e.Handled = true; }
        };
        Loaded += (_, _) => _box.Focus();
        Closed += (_, _) => { _search?.Cancel(); _debounce.Stop(); };
    }

    private void Accept()
    {
        if (_list.SelectedItem is not ListBoxItem { Tag: CityResult } && _list.Items.Count > 0 && _list.SelectedIndex < 0) _list.SelectedIndex = 0;
        if (_list.SelectedItem is ListBoxItem { Tag: CityResult chosen }) { _chosen = chosen; DialogResult = true; }
    }

    private async Task SearchAsync()
    {
        _search?.Cancel();
        using var source = _search = new CancellationTokenSource();
        try
        {
            var found = await CitySearch.SearchAsync(_box.Text, _arabic, source.Token);
            if (source.IsCancellationRequested) return;
            _list.Items.Clear();
            foreach (var city in found) _list.Items.Add(new ListBoxItem { Content = city.Display, Tag = city, Padding = new(8, 6, 8, 6) });
            if (found.Count > 0) _list.SelectedIndex = 0;
            _status.Text = found.Count > 0
                ? _app.T("Press Enter or double-click to choose.", "اضغط Enter أو انقر مرتين للاختيار.")
                : _app.T("No place found.", "لم يتم العثور على مكان.");
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or System.Text.Json.JsonException or TaskCanceledException or OperationCanceledException)
        {
            if (!source.IsCancellationRequested) _status.Text = _app.T("The search needs an internet connection.", "يحتاج البحث إلى اتصال بالإنترنت.");
        }
        finally { if (_search == source) _search = null; }
    }

    /// <summary>Shows the picker; null when cancelled.</summary>
    internal static CityResult? Pick(App app, Window? owner = null)
    {
        var picker = new CityPicker(app);
        if (owner?.IsVisible == true) { picker.Owner = owner; picker.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        return picker.ShowDialog() == true ? picker._chosen : null;
    }
}

/// <summary>The world clock's city search in a window of its own, for Settings (one city, or the clock's list).</summary>
internal static class WorldCityDialog
{
    internal static Window Create(string title, Func<IReadOnlyList<string>> chosen, Action<List<string>> save, int max)
    {
        var window = new Window
        {
            Title = title, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            UseLayoutRounding = true, WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/Palettes/Dark.xaml", UriKind.Relative) });
        window.SetResourceReference(Window.BackgroundProperty, "SettingsBackground");
        window.SetResourceReference(Window.ForegroundProperty, "TextPrimary");
        window.SetResourceReference(Window.FontFamilyProperty, "InterfaceFont");
        window.SetBinding(FrameworkElement.FlowDirectionProperty, new System.Windows.Data.Binding(nameof(UiText.FlowDirection)) { Source = UiText.Current });
        var editor = new Widgets.WorldCityEditor(chosen, save, max) { Width = 340, Margin = new(20, 16, 20, 18) };
        window.Content = editor;
        window.Loaded += (_, _) => editor.SearchBox.Focus();
        window.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) window.Close(); };
        return window;
    }

    internal static void Show(Window? owner, string title, Func<IReadOnlyList<string>> chosen, Action<List<string>> save, int max)
    {
        var window = Create(title, chosen, save, max);
        if (owner?.IsVisible == true) { window.Owner = owner; window.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        window.ShowDialog();
    }
}
