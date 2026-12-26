using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Dockhaven.Services;
using Dockhaven.Services.Ai;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// The ring of actions around the pointer: one button per action, the name of the highlighted one in the middle and, below, who
/// gets the text once an action is picked. Arrows go round, 1 to 9 pick, Enter or Space press the highlighted button.
/// </summary>
internal sealed class MarsRingView : Canvas
{
    internal const double Wide = 320, Tall = 400, Middle = 160;
    private const double Radius = 116, Disc = 54;

    private static readonly Style Round = (Style)XamlReader.Parse("""
        <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
          <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
          <Setter Property="Template">
            <Setter.Value>
              <ControlTemplate TargetType="Button">
                <Border x:Name="Disc" CornerRadius="27" BorderThickness="2" BorderBrush="#66FFFFFF" Background="#F01B222E">
                  <ContentPresenter/>
                </Border>
                <ControlTemplate.Triggers>
                  <Trigger Property="IsMouseOver" Value="True">
                    <Setter TargetName="Disc" Property="BorderBrush" Value="#FF7CCEFF"/>
                  </Trigger>
                  <Trigger Property="IsKeyboardFocused" Value="True">
                    <Setter TargetName="Disc" Property="BorderBrush" Value="#FF7CCEFF"/>
                    <Setter TargetName="Disc" Property="Background" Value="#FF2C4157"/>
                  </Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>
            </Setter.Value>
          </Setter>
        </Style>
        """);

    private readonly IReadOnlyList<MarsAction> _actions;

    internal event Action<MarsAction>? Picked;

    internal List<Button> Items { get; } = [];
    internal int Current { get; private set; }
    internal TextBlock Centre { get; } = new()
    {
        Width = 130, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, FontSize = 14, FontWeight = FontWeights.SemiBold,
        Foreground = Brushes.White
    };
    internal TextBlock Caption { get; } = new() { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Brushes.White };

    internal MarsRingView(IReadOnlyList<MarsAction> actions, string destination, string? note)
    {
        _actions = actions;
        Width = Wide;
        Height = Tall;
        Background = Brushes.Transparent;
        AutomationProperties.SetName(this, "Mars");

        var middle = new Border
        {
            Width = 144, Height = 80, CornerRadius = new CornerRadius(40), Background = Ui.Solid("#E01B222E"), Child = Centre,
            IsHitTestVisible = false
        };
        Centre.VerticalAlignment = VerticalAlignment.Center;
        Put(middle, Middle - 72, Middle - 40);

        for (var i = 0; i < actions.Count; i++)
        {
            var index = i;
            var face = new Grid();
            // The person's own actions have no icon: their first letter tells them apart.
            face.Children.Add(IconOf(actions[i].Id) is { } icon ? Ui.Icon(icon, 20, Brushes.White, null) : new TextBlock
            {
                Text = StringInfo.GetNextTextElement(actions[i].Title).ToUpper(CultureInfo.CurrentCulture), FontSize = 18, FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            });
            if (i < 9)
                face.Children.Add(new TextBlock
                {
                    Text = (i + 1).ToString(), FontSize = 10, Foreground = Ui.WhiteSoft, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3)
                });
            var item = new Button { Width = Disc, Height = Disc, Style = Round, Content = face, ToolTip = actions[i].Title };
            AutomationProperties.SetName(item, actions[i].Title);
            AutomationProperties.SetHelpText(item, note is null ? destination : destination + " " + note);
            if (i < 9) AutomationProperties.SetAcceleratorKey(item, (i + 1).ToString());
            item.Click += (_, _) => Pick(index);
            item.MouseEnter += (_, _) => Highlight(index);
            item.GotKeyboardFocus += (_, _) => Highlight(index);
            var (dx, dy) = MarsLayout.ItemCenter(i, actions.Count, Radius);
            Put(item, Middle + dx - Disc / 2, Middle + dy - Disc / 2);
            Items.Add(item);
        }

        Caption.Text = note is null ? destination : destination + "\n" + note;
        Put(new Border
        {
            Width = 280, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 6, 10, 6), Background = Ui.Solid("#F01B222E"), Child = Caption
        }, Middle - 140, Middle + Radius + Disc / 2 + 8);
        Highlight(0);
    }

    private void Put(UIElement element, double left, double top)
    {
        SetLeft(element, left);
        SetTop(element, top);
        Children.Add(element);
    }

    private static string? IconOf(string id) => id switch
    {
        "translate" => "IconGlobe", "explain" => "IconSearch", "examples" => "IconListCheck", "synonyms" => "IconSwap",
        "rewrite" => "IconEdit", "summarize" => "IconAlignLeft", "fix" => "IconCheck", "simplify" => "IconLeaf", _ => null
    };

    private void Highlight(int index)
    {
        Current = index;
        Centre.Text = _actions[index].Title;
    }

    private void Pick(int index) => Picked?.Invoke(_actions[index]);

    /// <summary>A key of the ring; false when it is not one. Right to left the ring is mirrored, so left and right change places.</summary>
    internal bool Press(Key key, bool rightToLeft)
    {
        var number = key is >= Key.D1 and <= Key.D9 ? key - Key.D1 : key is >= Key.NumPad1 and <= Key.NumPad9 ? key - Key.NumPad1 : -1;
        if (number >= 0)
        {
            if (number >= Items.Count) return false;
            Pick(number);
            return true;
        }
        var next = key switch
        {
            Key.Down => Current + 1,
            Key.Up => Current - 1,
            Key.Right => Current + (rightToLeft ? -1 : 1),
            Key.Left => Current + (rightToLeft ? 1 : -1),
            Key.Home => 0,
            Key.End => Items.Count - 1,
            _ => int.MinValue
        };
        if (next == int.MinValue) return false;
        Highlight((next + Items.Count) % Items.Count);
        Items[Current].Focus();
        return true;
    }
}

/// <summary>
/// The keys that were already down when a window of Mars opened or came back to the front, such as the shortcut's own held a
/// moment too long, do nothing in it until they have come up: a repeating Space or digit would pick an action and send the text.
/// </summary>
internal static class HeldKeys
{
    /// <summary>Call in the constructor, before the window adds a key handler of its own: a handled key does not reach that one.</summary>
    /// <returns>Notes the keys that are down now: for a shortcut that arrives while the window is in front already.</returns>
    internal static Action Ignore(Window window, Func<int, bool>? isDown)
    {
        isDown ??= key => GetAsyncKeyState(key) < 0;
        var held = new HashSet<int>();
        void Note()
        {
            held.Clear(); // one that came up while another window was in front is free again
            for (var key = 0x08 /* below it are the mouse buttons */; key <= 0xFE; key++)
                if (isDown(key)) held.Add(key);
        }
        static int Of(KeyEventArgs e) => KeyInterop.VirtualKeyFromKey(e.Key switch
        {
            Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, Key.DeadCharProcessed => e.DeadCharProcessedKey, _ => e.Key
        });
        Note();
        window.Activated += (_, _) => Note();
        window.PreviewKeyDown += (_, e) => e.Handled |= held.Contains(Of(e));
        window.PreviewKeyUp += (_, e) => e.Handled |= held.Remove(Of(e));
        return Note;
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
}

/// <summary>The window of the ring, centred on the pointer. Esc, another window coming to the front or a click beside the actions closes it.</summary>
internal sealed class MarsRingWindow : Window
{
    private readonly MarsRingView _view;
    private readonly Point _pointer;
    private bool _closing;

    /// <param name="pointer">In screen pixels.</param>
    internal MarsRingWindow(MarsRingView view, Point pointer, Func<int, bool>? isDown = null)
    {
        _view = view;
        _pointer = pointer;
        Title = "Mars";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = MarsRingView.Wide;
        Height = MarsRingView.Tall;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Top = -4000;
        GpuTransparency.Prepare(this);
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        FlowDirection = UiText.Current.FlowDirection;
        KeyboardNavigation.SetTabNavigation(view, KeyboardNavigationMode.Cycle);
        Content = view;
        HeldKeys.Ignore(this, isDown);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (Keyboard.Modifiers != ModifierKeys.None || !view.Press(e.Key, FlowDirection == FlowDirection.RightToLeft)) return;
            e.Handled = true;
        };
        view.MouseLeftButtonUp += (_, e) => { if (ReferenceEquals(e.OriginalSource, view)) Close(); };
        Deactivated += (_, _) => { if (!_closing) Close(); };
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        GpuTransparency.Apply(this);
    }

    internal void Present()
    {
        Show();
        var (x, y) = ((int)_pointer.X, (int)_pointer.Y);
        var scale = Displays.DpiAt(x, y) / 96.0;
        var at = MarsLayout.Around(Displays.FromPoint(_pointer).Work, x, y, (int)(MarsRingView.Wide * scale), (int)(MarsRingView.Tall * scale),
            (int)(MarsRingView.Middle * scale));
        // Twice: the first move to a screen with another scaling resizes the window on the way.
        for (var i = 0; i < 2; i++) Displays.Move(Displays.Handle(this), at);
        Activate();
        _view.Items[0].Focus();
    }
}
