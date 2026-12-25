using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dockhaven.Services;
using static Dockhaven.DesktopWidgets.Desk;

namespace Dockhaven;

internal sealed partial class AltTabSwitcher
{
    private Window? _search;

    private static Window? _fromShortcut;

    /// <summary>
    /// A recorded shortcut cannot be held like Alt+Tab, so it opens the search list of the open windows, which stays until one is picked.
    /// It needs no switcher, so it works with the switcher off and adds nothing to the keyboard hook.
    /// </summary>
    internal static void OpenFromShortcut()
    {
        if (_fromShortcut is { } open)
        {
            open.Activate();
            return;
        }
        _fromShortcut = ShowGridSearch([.. Enumerate()]);
        _fromShortcut.Closed += (_, _) => _fromShortcut = null;
    }

    private void OpenGridSearch()
    {
        if (_search is { } existing) { End(); existing.Activate(); return; }
        var entries = _items.ToArray();
        End();
        _search = ShowGridSearch(entries);
        _search.Closed += (_, _) => _search = null;
    }

    private static Window ShowGridSearch(Entry[] entries)
    {
        N.GetCursorPos(out var cursor);
        var monitor = N.MonitorFromPoint(cursor, 2);
        var window = MainWindow.LayoutDialog(UiText.Get("AltTabGrid"), out var body);
        window.Topmost = true;
        var search = new TextBox { Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetName(search, L("Pencere ara", "Search open windows", "البحث في النوافذ المفتوحة"));
        var scope = new ComboBox { Margin = new Thickness(0, 0, 0, 8), SelectedIndex = 0 };
        scope.Items.Add(L("Tüm ekranlar", "All monitors", "كل الشاشات"));
        scope.Items.Add(L("Bu ekran", "This monitor", "هذه الشاشة"));
        scope.SelectedIndex = 0;
        AutomationProperties.SetName(scope, L("Ekran filtresi", "Monitor scope", "نطاق الشاشة"));
        var empty = new TextBlock { Text = L("Pencere bulunamadı", "No matching windows", "لا توجد نوافذ مطابقة") };
        var results = new WrapPanel();
        var buttons = new List<Button>();
        body.Children.Add(search);
        body.Children.Add(scope);
        body.Children.Add(empty);
        body.Children.Add(results);
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; window.Close(); }
            else if (search.IsKeyboardFocused && buttons.FirstOrDefault() is { } first)
            {
                if (e.Key == Key.Down) { e.Handled = true; first.Focus(); }
                else if (e.Key == Key.Enter) { e.Handled = true; first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
            }
        };
        window.Loaded += (_, _) => search.Focus();
        window.SourceInitialized += (_, _) =>
        {
            if (!Displays.TryGetAreas(monitor, out _, out var work)) return;
            var handle = Displays.Handle(window);
            var display = Displays.Read().FirstOrDefault(d => d.Handle == monitor);
            var scale = Math.Max(96, Displays.MonitorDpi(display, handle)) / 96d;
            var width = Math.Min(work.Width, (int)Math.Round(window.Width * scale));
            var initialHeight = Math.Min(work.Height, (int)Math.Round(360 * scale));
            window.MaxHeight = work.Height / scale;
            try
            {
                Displays.Move(handle, new Int32Rect(work.X + (work.Width - width) / 2,
                    work.Y + (work.Height - initialHeight) / 2, width, initialHeight));
            }
            catch (System.ComponentModel.Win32Exception) { }
        };
        search.TextChanged += (_, _) => Refresh();
        scope.SelectionChanged += (_, _) => Refresh();
        Refresh();
        window.Show();
        return window;

        void Refresh()
        {
            var query = search.Text.Trim();
            buttons.Clear();
            results.Children.Clear();
            foreach (var entry in entries)
            {
                if (!N.IsWindowVisible(entry.Handle) || scope.SelectedIndex == 1 && Displays.MonitorFromWindow(entry.Handle, 2) != monitor ||
                    !MatchesGridSearch(entry, query, CultureInfo.CurrentCulture.CompareInfo)) continue;
                var image = new Image { Source = entry.Picture ?? (entry.Path is { } path ? FlipOverlay.GetIcon(path) : null), Height = 80 };
                var card = new StackPanel { Width = 142 };
                card.Children.Add(image);
                card.Children.Add(new TextBlock { Text = entry.Title, TextTrimming = TextTrimming.CharacterEllipsis });
                card.Children.Add(new TextBlock { Text = entry.Process });
                var button = new Button { Content = card, Padding = new Thickness(8), Margin = new Thickness(0, 0, 8, 8) };
                AutomationProperties.SetName(button, $"{entry.Title}, {entry.Process}");
                button.Click += (_, _) => { window.Close(); ActivateEntry(entry); };
                results.Children.Add(button);
                buttons.Add(button);
            }
            empty.Visibility = buttons.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    internal static bool MatchesGridSearch(Entry entry, string query, CompareInfo compare) =>
        QuickSearchActions.NameRank(entry.Title, query, compare) != int.MaxValue ||
        QuickSearchActions.NameRank(entry.Process, query, compare) != int.MaxValue;
}
