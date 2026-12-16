using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>Shows the input language of the window in front ("EN", "TR", "ع"). Click switches to the next one, right-click lists all of them. Hidden while only one layout is installed.</summary>
public sealed class KeyboardLayoutWidget : DockWidget
{
    private readonly Button _tile;
    private readonly TextBlock _label;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
    private string _last = "";
    private bool _single;

    public KeyboardLayoutWidget()
    {
        _label = Ui.Text("", 13, FontWeights.SemiBold);
        _tile = Ui.Tile(_label, (_, _) => SwitchNext(), 12);
        _tile.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty, new System.Windows.Data.Binding("[Widget_keyboardlayout]") { Source = UiText.Current });
        _tile.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("[Widget_keyboardlayout]") { Source = UiText.Current });
        _tile.MouseRightButtonUp += (_, e) => { ShowMenu(); e.Handled = true; };
        _tile.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Apps) { ShowMenu(); e.Handled = true; } };
        _timer.Tick += (_, _) => Update();
    }

    public override string Id => WidgetIds.KeyboardLayout;
    public override FrameworkElement View => _tile;
    public override void Start() { Update(); _timer.Start(); }
    public override void Stop() => _timer.Stop();
    public override void SetLive(bool live) { if (live) { Update(); _timer.Start(); } else _timer.Stop(); }

    private void Update()
    {
        var installed = KeyboardLayouts.Installed();
        var single = installed.Count < 2;
        if (single != _single || _tile.Visibility == Visibility.Collapsed != single)
        {
            _single = single;
            _tile.Visibility = single ? Visibility.Collapsed : Visibility.Visible;
            RaiseLayoutChanged();
        }
        if (single) return;
        var label = KeyboardLayouts.Label(KeyboardLayouts.LanguageId(KeyboardLayouts.Current()));
        if (label == _last) return;
        _last = label;
        _label.Text = label;
        RaiseLayoutChanged();
    }

    private void SwitchNext()
    {
        var next = KeyboardLayouts.Next(KeyboardLayouts.Installed(), KeyboardLayouts.Current());
        if (next is { } layout && !KeyboardLayouts.Activate(layout)) AppLog.Write("Keyboard layout: no window in front to switch");
    }

    private void ShowMenu()
    {
        var current = KeyboardLayouts.Current();
        var menu = new ContextMenu { PlacementTarget = _tile, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        foreach (var layout in KeyboardLayouts.Installed())
        {
            var id = KeyboardLayouts.LanguageId(layout);
            var item = new MenuItem { Header = KeyboardLayouts.Label(id) + "  " + KeyboardLayouts.Name(id), IsChecked = layout == current };
            System.Windows.Automation.AutomationProperties.SetName(item, KeyboardLayouts.Name(id));
            var target = layout;
            item.Click += (_, _) => KeyboardLayouts.Activate(target);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
}
