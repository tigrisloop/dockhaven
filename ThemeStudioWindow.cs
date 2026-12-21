using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// The Theme Studio: edit the colours of a look and see them on the real dock at once. Nothing is saved until "Save" and a look that
/// could not be read (see <see cref="ThemeFile.Check"/>) cannot be saved. Closing without saving puts the saved look back.
/// </summary>
internal sealed class ThemeStudioWindow : Window
{
    private readonly ThemeStudioState _state;
    private readonly Action<ThemeFile> _preview;
    private readonly Action _endPreview;
    private readonly Func<ThemeFile, bool> _save;
    private readonly Dictionary<string, (TextBox Box, Border Swatch)> _rows = [];
    private readonly TextBox _name = new() { MaxLength = ThemeFile.MaxNameLength, Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ComboBox _base = new() { Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _undo, _redo, _saveButton;
    private bool _loading, _saved;
    // One restartable timer: typing a colour applies the theme to the whole app once it settles, not on every key that forms a valid colour.
    private readonly System.Windows.Threading.DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };

    internal ThemeStudioWindow(ThemeFile start, Action<ThemeFile> preview, Action endPreview, Func<ThemeFile, bool> save)
    {
        _state = new ThemeStudioState(start);
        _preview = preview;
        _endPreview = endPreview;
        _save = save;
        Title = UiText.Get("StudioTitle");
        Width = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FlowDirection = UiText.Current.FlowDirection;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/Palettes/Dark.xaml", UriKind.Relative) });
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SurfacePopup");
        SetResourceReference(ForegroundProperty, "TextPrimary");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");

        var root = new StackPanel { Margin = new Thickness(18) };
        root.Children.Add(Row(UiText.Get("StudioName"), _name));
        _base.ItemsSource = new[] { UiText.Get("StudioBaseDark"), UiText.Get("StudioBaseLight") };
        root.Children.Add(Row(UiText.Get("StudioBase"), _base));
        foreach (var field in ThemeStudioState.Fields) root.Children.Add(ColourRow(field));
        root.Children.Add(_status);

        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        _undo = Button(UiText.Get("StudioUndo"), () => Move(_state.Undo()));
        _redo = Button(UiText.Get("StudioRedo"), () => Move(_state.Redo()));
        _saveButton = Button(UiText.Get("StudioSave"), SaveNow);
        buttons.Children.Add(_saveButton);
        buttons.Children.Add(_undo);
        buttons.Children.Add(_redo);
        buttons.Children.Add(Button(UiText.Get("StudioClose"), Close));
        root.Children.Add(buttons);
        Content = root;

        _name.TextChanged += (_, _) => { if (!_loading) { _state.SetName(_name.Text); Changed(); } };
        _base.SelectionChanged += (_, _) => { if (!_loading && _base.SelectedIndex >= 0) { _state.SetBase(_base.SelectedIndex == 1); Changed(); } };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z) { Move(_state.Undo()); e.Handled = true; }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Y) { Move(_state.Redo()); e.Handled = true; }
        };
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); _preview(_state.Current); };
        Closed += (_, _) => { _previewTimer.Stop(); if (!_saved) _endPreview(); };
        Load(start);
        Show();
    }

    private static FrameworkElement Row(string label, FrameworkElement control)
    {
        var panel = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
        var text = new TextBlock { Text = label, Width = 130, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(text, Dock.Left);
        panel.Children.Add(text);
        panel.Children.Add(control);
        AutomationProperties.SetName(control, label);
        return panel;
    }

    private FrameworkElement ColourRow(string field)
    {
        var box = new TextBox { MaxLength = 9, Width = 110, FontFamily = new FontFamily("Consolas") };
        var swatch = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Margin = new Thickness(8, 0, 0, 0) };
        swatch.SetResourceReference(Border.BorderBrushProperty, "WidgetTileStroke");
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(box);
        line.Children.Add(swatch);
        _rows[field] = (box, swatch);
        box.TextChanged += (_, _) =>
        {
            if (_loading) return;
            var ok = _state.Set(field, box.Text);
            box.BorderBrush = ok || box.Text.Length == 0 ? null : Brushes.OrangeRed;
            if (ok)
            {
                AutomationProperties.SetItemStatus(box, "");
                Changed();
                return;
            }
            // A red border alone is invisible to a screen reader and to anyone who cannot tell red apart: say it in words, in the status line too.
            if (box.Text.Length == 0) return;
            var bad = UiText.Get("StudioColourBad");
            AutomationProperties.SetItemStatus(box, bad);
            _status.Text = bad;
            _status.SetResourceReference(TextBlock.ForegroundProperty, "NotificationBrush");
            AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        };
        return Row(UiText.Get("StudioField_" + field), line);
    }

    private Button Button(string text, Action click)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 4), Padding = new Thickness(12, 5, 12, 5) };
        if (TryFindResource("SettingsButton") is Style style) button.Style = style;
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => click();
        return button;
    }

    private void Move(bool changed)
    {
        if (!changed) return;
        Load(_state.Current);
    }

    /// <summary>Puts a file's values into the controls without treating them as edits.</summary>
    private void Load(ThemeFile file)
    {
        _loading = true;
        try
        {
            _name.Text = file.Name;
            _base.SelectedIndex = file.Base == "light" ? 1 : 0;
            foreach (var (field, row) in _rows)
            {
                var hex = ThemeStudioState.Get(file, field);
                if (!string.Equals(row.Box.Text, hex, StringComparison.OrdinalIgnoreCase)) row.Box.Text = hex;
                row.Swatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            }
        }
        finally { _loading = false; }
        Changed();
    }

    private void Changed()
    {
        foreach (var (field, row) in _rows)
            if (ThemeStudioState.NormalizeHex(row.Box.Text) is { } hex) row.Swatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        var problem = _state.Problem;
        _status.Text = problem is null ? UiText.Get("StudioOk") : problem.Message;
        _status.SetResourceReference(TextBlock.ForegroundProperty, problem is null ? "TextSecondary" : "NotificationBrush");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _saveButton.IsEnabled = problem is null;
        _undo.IsEnabled = _state.CanUndo;
        _redo.IsEnabled = _state.CanRedo;
        if (problem is null) { _previewTimer.Stop(); _previewTimer.Start(); }
    }

    private void SaveNow()
    {
        if (!_state.CanSave) return;
        if (!_save(_state.Current)) { _status.Text = UiText.Get("ThemeTooMany"); return; }
        _saved = true;
        Close();
    }
}
