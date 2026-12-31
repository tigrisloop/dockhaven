using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven;

internal enum CaptureKind { Area, Window, Screen, Scrolling }

/// <summary>Where the buttons of the editor and of a pin send a picture. A test gives its own, so it touches nothing of the person's.</summary>
internal sealed record CaptureTargets(Func<BitmapSource, bool> Copy, Func<string> Folder, Func<BitmapSource, bool, bool> Pin,
    Func<BitmapSource, string?, string?>? Keep = null)
{
    internal static CaptureTargets Real { get; } = new(CaptureFile.Copy,
        () => CaptureFile.Folder(((App)Application.Current).FeaturePreferences.Current.Capture?.SaveFolder),
        (picture, keepable) => PinnedCaptureWindow.Pin(picture, Real!, keepable),
        CaptureHistory.Shared.Keep);
}

/// <summary>
/// Capture Studio's editor: arrows, text, numbered steps, highlight, blur and cover on a captured picture, with the mouse or the
/// keyboard. What is on screen is <see cref="CaptureMarks.Render"/> of the capture, so a blurred part is blurred in the pixels. The
/// capture stays in memory and is let go when the window closes. It leaves only when the person copies, saves or pins it, always as
/// that rendered picture; nothing of it is logged.
/// </summary>
internal sealed class CaptureEditorWindow : Window
{
    private static readonly List<CaptureEditorWindow> Open = [];
    private BitmapSource? _picture;
    private CaptureMarks _marks = new();
    private readonly int _width, _height;
    private readonly double _unit;
    private readonly Func<bool> _discard;
    private readonly CaptureTargets _to;
    private IReadOnlyList<CaptureMark> _kept = []; // the marks as they were last copied, saved or pinned
    private IReadOnlyList<CaptureMark>? _drawn; // the marks that are in the shown picture; with any others nothing leaves
    private string? _saved;                      // the file this capture was saved to
    private string? _inHistory;                  // what screenshot history holds of this capture
    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly Canvas _overlay = new() { Background = Brushes.Transparent, ClipToBounds = true };
    private readonly Rectangle _band = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Line _line = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Grid _cursor = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly ScrollViewer? _viewport;
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(14, 0, 14, 10) };
    private readonly Dictionary<MarkKind, RadioButton> _tools = [];
    private MarkKind _tool;
    private Point? _from;                        // where the mark being dragged starts
    private Point _at;                           // where the keyboard is on the picture
    private (TextBox Box, Point At)? _typing;
    private bool _asking, _discarded, _closed;

    /// <summary>Captures and opens the editor. <paramref name="delayMs"/> lets a window that is closing (Quick Search, Start) fade out first.</summary>
    internal static async void Capture(CaptureKind kind, int delayMs = 0)
    {
        try
        {
            string? status = null;
            bool activate = true;
            // Screenshot history, while on: what was on the screen says whether this capture may be kept.
            var keepable = false;
            Action<Int32Rect, IReadOnlyList<ScreenCapture.VisibleWindow>>? taken = null;
            if (CaptureHistory.Shared.On)
                taken = (area, present) =>
                {
                    keepable = !CaptureHistory.Shows(area, present, ((App)Application.Current).Prefs.ClipboardExcludedApps, CaptureHistory.ProgramName, HoldsUnkept);
                    if (!keepable) status = string.Join(" ", new[] { status, UiText.Get("CaptureHistoryExcluded") }.OfType<string>());
                };
            var hint = kind switch
            {
                CaptureKind.Scrolling => "CaptureHintScrolling",
                CaptureKind.Window => "CaptureHintWindow",
                _ => "CaptureHintArea"
            };
            Func<string, Task<BitmapSource?>>? pick = kind switch
            {
                CaptureKind.Scrolling => PickScrolling,
                CaptureKind.Window => pickerHint => ScreenCapture.PickWindow(pickerHint, warnings =>
                {
                    if (warnings.Count > 0) status = string.Join(" ", warnings.Select(key => UiText.Get(key)));
                }, taken),
                CaptureKind.Screen => pickerHint => ScreenCapture.PickScreen(pickerHint, taken),
                _ => taken is null ? null : pickerHint => ScreenCapture.PickArea(pickerHint, taken)
            };
            await ScreenCapture.RegionAsync(UiText.Get(hint), delayMs, picture =>
            {
                var editor = new CaptureEditorWindow(picture, scrolling: kind == CaptureKind.Scrolling) { ShowActivated = activate, Keepable = keepable };
                if (status is { } message) editor.Loaded += (_, _) => editor.Say(message);
                editor.Show();
                if (activate) editor.Activate();
                return Task.FromResult(true);
            }, pick);

            async Task<BitmapSource?> PickScrolling(string pickerHint)
            {
                if (await ScreenCapture.PickScrollWindow(pickerHint) is not { } target) return null;
                var present = taken is null ? null : ScreenCapture.Present();
                var result = await ScrollCapture.CaptureAsync(target);
                activate = result.Stop != ScrollStop.WindowLost && !SessionPause.Paused;
                status = result.Stop switch
                {
                    ScrollStop.Complete => null,
                    ScrollStop.Cancelled when result.Picture is null => null,
                    _ => UiText.Get("CaptureScroll" + result.Stop)
                };
                if (result.Picture is null && status is not null) Ui.ShowHud("IconCamera", status);
                if (result.Picture is not null && present is not null)
                {
                    present.AddRange(ScreenCapture.Present());
                    taken!(target.Viewport, present);
                }
                return result.Picture;
            }
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException or ArgumentException or OutOfMemoryException)
        {
            Ui.ShowHud("IconCamera", UiText.Get("CaptureFailed"));
        }
    }

    /// <param name="picture">The captured picture, in real pixels.</param>
    /// <param name="discard">Asks whether a marked picture may be thrown away; a test answers for the person.</param>
    /// <param name="to">Where copy, save and pin go; a test gives its own.</param>
    /// <param name="scrolling">Allows a tall capture to be inspected at the editor's width.</param>
    internal CaptureEditorWindow(BitmapSource picture, Func<bool>? discard = null, CaptureTargets? to = null, bool scrolling = false)
    {
        _to = to ?? CaptureTargets.Real;
        if (scrolling) _viewport = new ScrollViewer { Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _picture = picture;
        _width = picture.PixelWidth;
        _height = picture.PixelHeight;
        _unit = CaptureMarks.Unit(_width, _height);
        _at = new Point(_width / 2, _height / 2);
        _discard = discard ?? (() => GlassDialog.Confirm(UiText.Get("CaptureTitle"), UiText.Get(SavedShowsMore ? "CaptureSavedOld" : "CaptureDiscard"),
            UiText.Get(SavedShowsMore ? "Close" : "CaptureDiscardYes"), UiText.Get("CaptureDiscardNo"), owner: this));

        Title = UiText.Get("CaptureTitle");
        MinWidth = 560;
        MinHeight = 380;
        Width = Math.Min(Math.Max(880, _width + 60), SystemParameters.WorkArea.Width * 0.9); // 880: the toolbar in one row
        Height = Math.Min(Math.Max(520, _height + 170), SystemParameters.WorkArea.Height * 0.9);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SurfacePopup");
        SetResourceReference(ForegroundProperty, "TextPrimary");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        SetBinding(FlowDirectionProperty, new Binding(nameof(UiText.FlowDirection)) { Source = UiText.Current });

        var root = new DockPanel();
        var toolbar = Toolbar();
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        _status.Text = UiText.Get("CaptureKeys");
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(_status);
        Surface = Picture();
        root.Children.Add(Surface);
        Content = root;

        Tool = MarkKind.Arrow;
        Refresh();
        AltTabSwitcher.KeepNoPicture(this); // a picture kept from before a blur would still show what it hides
        Loaded += (_, _) => Surface.Focus();
        PreviewKeyDown += (_, e) => { if (Command(e.Key, Keyboard.Modifiers)) e.Handled = true; };
        Closing += (_, e) =>
        {
            CommitText();
            // A mark taken off since the last copy, save or pin is a change too: the file still has it.
            if (_discarded || !SavedShowsMore && _marks.All.SequenceEqual(_kept)) return;
            // Asked after this returns: when Windows or Dockhaven closes everything, the cancel is ignored and no question holds it up.
            e.Cancel = true;
            Dispatcher.BeginInvoke(() =>
            {
                if (_closed || _asking) return;
                _asking = true;
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; // the question would be hidden with it
                _discarded = _discard();
                _asking = false;
                if (_discarded && !_closed) Close();
            });
        };
        Closed += (_, _) =>
        {
            _closed = true;
            Open.Remove(this);
            _image.Source = null;
            _picture = null;
            _marks = new();
        };
        Open.Add(this);
    }

    /// <summary>The picture as the keyboard and Narrator reach it.</summary>
    internal UserControl Surface { get; }

    internal CaptureMarks Marks => _marks;

    /// <summary>Screenshot history may keep what leaves this editor: it is on, and no excluded app was in the capture.</summary>
    internal bool Keepable { get; init; }

    /// <summary>Whether the window is an editor or a pin of Dockhaven's that shows a capture screenshot history may not keep.</summary>
    internal static bool HoldsUnkept(nint window) => window != 0
        && Open.Where(editor => !editor.Keepable).Cast<Window>().Concat(PinnedCaptureWindow.All.Where(pin => !pin.Keepable))
            .Any(held => held.CheckAccess() && new WindowInteropHelper(held).Handle == window);

    /// <summary>The words of the status line.</summary>
    internal string Status => _status.Text;

    /// <summary>Makes the picture that is shown; a test gives one that fails.</summary>
    internal Func<BitmapSource, IReadOnlyList<CaptureMark>, BitmapSource> Render { get; set; } = CaptureMarks.Render;

    /// <summary>The picture with its marks, the one thing that may be kept; null once the window is closed.</summary>
    internal BitmapSource? Shown => _image.Source as BitmapSource;

    internal TextBox? Typing => _typing?.Box;

    /// <summary>The saved file lacks a blur or cover made since: saving took the earlier ones out of the marks.</summary>
    internal bool SavedShowsMore => _saved is not null && _marks.All.Any(CaptureMarks.Hides);

    internal MarkKind Tool
    {
        get => _tool;
        set
        {
            CommitText();
            EndDrag();
            _tool = value;
            _tools[value].IsChecked = true;
        }
    }

    // ---- what is on the window ----

    private WrapPanel Toolbar()
    {
        var bar = new WrapPanel { Margin = new Thickness(11, 10, 11, 8) };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 4) };
        AutomationProperties.SetName(tools, UiText.Get("CaptureTools"));
        foreach (var kind in Enum.GetValues<MarkKind>())
        {
            var name = UiText.Get("CaptureTool" + kind);
            var tool = new RadioButton { Content = name, Tag = kind, ToolTip = $"{name} ({(int)kind + 1})" };
            tool.SetResourceReference(StyleProperty, "SettingsChoice");
            AutomationProperties.SetName(tool, name);
            // Not Click: Narrator's selection does not raise it.
            tool.Checked += (_, _) => { if (Tool != kind) Tool = kind; };
            _tools[kind] = tool;
            tools.Children.Add(tool);
        }
        bar.Children.Add(tools);
        bar.Children.Add(Action("StudioUndo", "Ctrl+Z", () => Undo(redo: false)));
        bar.Children.Add(Action("StudioRedo", "Ctrl+Y", () => Undo(redo: true)));
        bar.Children.Add(Action("CaptureCopy", "Ctrl+C", Copy));
        bar.Children.Add(Action("CaptureSave", "Ctrl+S", Save));
        bar.Children.Add(Action("CapturePin", "Ctrl+P", Pin));
        bar.Children.Add(Action("Close", "Esc", Close));
        return bar;
    }

    private static Button Action(string key, string keys, Action click)
    {
        var name = UiText.Get(key);
        var button = new Button { Content = name, ToolTip = $"{name} ({keys})", Margin = new Thickness(3, 0, 3, 4) };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    private UserControl Picture()
    {
        foreach (var shape in new Shape[] { _band, _line })
        {
            shape.Stroke = Brushes.OrangeRed;
            shape.StrokeThickness = 2 * _unit;
            shape.StrokeDashArray = [4, 2];
            _overlay.Children.Add(shape);
        }
        foreach (var (stroke, thickness) in new[] { (Brushes.White, 4 * _unit), (Brushes.Black, 1.5 * _unit) })
            _cursor.Children.Add(new Ellipse { Width = 18 * _unit, Height = 18 * _unit, Stroke = stroke, StrokeThickness = thickness });
        _overlay.Children.Add(_cursor);

        // One unit here is one pixel of the capture, so the mouse's place in the overlay is a place in the picture.
        var sheet = new Grid { Width = _width, Height = _height };
        sheet.Children.Add(_image);
        sheet.Children.Add(_overlay);

        _overlay.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Surface.Focus();
            _cursor.Visibility = Visibility.Collapsed;
            Press(e.GetPosition(_overlay));
            if (_from is not null) _overlay.CaptureMouse();
        };
        _overlay.MouseMove += (_, e) => Drag(e.GetPosition(_overlay));
        _overlay.MouseLeftButtonUp += (_, e) =>
        {
            Release(e.GetPosition(_overlay));
            _overlay.ReleaseMouseCapture();
        };
        _overlay.LostMouseCapture += (_, _) => EndDrag();
        // In the text box a right click is for its own menu.
        _overlay.MouseRightButtonUp += (_, e) => { if (_typing is null) RemoveAt(e.GetPosition(_overlay)); };

        var view = new Viewbox { Child = sheet, StretchDirection = StretchDirection.DownOnly };
        if (_viewport is not null) _viewport.Content = view;
        var surface = new UserControl
        {
            Content = (FrameworkElement?)_viewport ?? view,
            Focusable = true, IsTabStop = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(14, 0, 14, 8), Cursor = Cursors.Cross
        };
        AutomationProperties.SetName(surface, UiText.Get("CapturePicture"));
        AutomationProperties.SetHelpText(surface, UiText.Get("CaptureKeys"));
        surface.KeyDown += (_, e) =>
        {
            if (e.OriginalSource == surface && OnPicture(e.Key, Keyboard.Modifiers)) e.Handled = true;
        };
        return surface;
    }

    // ---- making marks ----

    private Point Inside(Point at) => new(Math.Clamp(at.X, 0, _width), Math.Clamp(at.Y, 0, _height));

    /// <summary>The mouse goes down, or Enter: a step stands at once, text is typed there, the other tools start to drag.</summary>
    internal void Press(Point at)
    {
        CommitText();
        at = Inside(at);
        if (Tool == MarkKind.Step) Add(new(MarkKind.Step, at, at));
        else if (Tool == MarkKind.Text) Type(at);
        else
        {
            _from = at;
            Drag(at);
        }
    }

    /// <summary>Shows where the mark would go; the picture itself changes when it is let go.</summary>
    internal void Drag(Point to)
    {
        if (_from is not { } from) return;
        to = Inside(to);
        if (Tool == MarkKind.Arrow)
        {
            (_line.X1, _line.Y1, _line.X2, _line.Y2) = (from.X, from.Y, to.X, to.Y);
            _line.Visibility = Visibility.Visible;
            return;
        }
        var rect = new Rect(from, to);
        Canvas.SetLeft(_band, rect.Left);
        Canvas.SetTop(_band, rect.Top);
        (_band.Width, _band.Height, _band.Visibility) = (rect.Width, rect.Height, Visibility.Visible);
    }

    internal void Release(Point at)
    {
        if (_from is not { } from) return;
        EndDrag();
        at = Inside(at);
        double wide = Math.Abs(at.X - from.X), high = Math.Abs(at.Y - from.Y);
        if (wide < 4 && high < 4) return; // a click
        var mark = new CaptureMark(Tool, from, at);
        // A line would hide nothing, and must not be said to be there.
        if (CaptureMarks.Hides(mark) && Math.Min(wide, high) < 4) Say(UiText.Get("CaptureNoArea"));
        else Add(mark);
    }

    private void EndDrag()
    {
        _from = null;
        _band.Visibility = _line.Visibility = Visibility.Collapsed;
    }

    private void Type(Point at)
    {
        var box = new TextBox
        {
            MaxLength = 200, MinWidth = 60 * _unit, FontFamily = new FontFamily("Segoe UI"), FontSize = CaptureMarks.TextSize * _unit,
            FontWeight = FontWeights.SemiBold, Background = Ui.Solid("#FFE5383B"), Foreground = Brushes.White, CaretBrush = Brushes.White,
            Padding = new Thickness(5 * _unit, 1, 5 * _unit, 1)
        };
        AutomationProperties.SetName(box, UiText.Get("CaptureTextName"));
        Canvas.SetTop(box, at.Y);
        // Like the drawn text: it starts at the point and runs the way it is read; an empty box follows the interface.
        void Turn()
        {
            var right = box.Text.Length > 0 ? CaptureMarks.RightToLeft(box.Text) : UiText.Current.FlowDirection == FlowDirection.RightToLeft;
            box.FlowDirection = right ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            Canvas.SetLeft(box, right ? double.NaN : at.X);
            Canvas.SetRight(box, right ? _width - at.X : double.NaN);
        }
        Turn();
        box.TextChanged += (_, _) => Turn();
        box.Loaded += (_, _) => box.Focus();
        _typing = (box, at);
        _overlay.Children.Add(box);
    }

    /// <summary>The text being typed becomes a mark; an empty one is dropped.</summary>
    internal void CommitText()
    {
        if (TakeBox() is { } typed && !string.IsNullOrWhiteSpace(typed.Box.Text))
            Add(new(MarkKind.Text, typed.At, typed.At, typed.Box.Text.Trim()));
    }

    private (TextBox Box, Point At)? TakeBox()
    {
        if (_typing is not { } typing) return null;
        _typing = null;
        _overlay.Children.Remove(typing.Box);
        Surface.Focus();
        return typing;
    }

    private void Add(CaptureMark mark)
    {
        _marks.Add(mark);
        if (Refresh()) Say(UiText.Format("CaptureAdded", UiText.Get("CaptureTool" + mark.Kind)));
    }

    internal void RemoveAt(Point at)
    {
        if (!_marks.RemoveAt(at, _unit, new Size(_width, _height))) return;
        if (Refresh()) Say(UiText.Get("CaptureRemoved"));
    }

    private void Undo(bool redo)
    {
        CommitText();
        EndDrag();
        if (redo ? _marks.Redo() : _marks.Undo()) Refresh();
    }

    // ---- copy, save and pin ----

    /// <summary>The one picture that may leave the editor: what is shown, with the text still being typed made part of it.</summary>
    private BitmapSource? Finished()
    {
        // A mark still being made is not in the picture: what it is about to hide would leave with it.
        if (_from is not null)
        {
            Say(UiText.Get("CaptureFinishMark"));
            return null;
        }
        CommitText();
        if (ReferenceEquals(_drawn, _marks.All)) return Shown;
        Say(UiText.Get("CaptureRenderFailed"));
        return null;
    }

    private void Copy()
    {
        if (Finished() is not { } picture) return;
        if (!_to.Copy(picture)) { Say(UiText.Get("CaptureCopyFailed")); return; }
        _kept = _marks.All;
        Remember(picture);
        Say(UiText.Get(SavedShowsMore ? "CaptureCopiedSavedOld" : "CaptureCopied"));
    }

    private void Save()
    {
        if (Finished() is not { } picture || _picture is null) return;
        var failed = _saved is null ? "CaptureSaveFailed" : "CaptureSaveFailedOld";
        try
        {
            // The file is flat, and then the editor is too, where something was hidden. That picture is made before the file is
            // written: a saved file never leaves an editor that can still undo what the file hides.
            var flat = _marks.Bake(_picture, Render);
            _saved = CaptureFile.Save(picture, _to.Folder(), _saved, DateTime.Now);
            _picture = flat.Picture;
            flat.Keep();
        }
        catch (Exception ex) when (CaptureFile.Failed(ex))
        {
            Say(UiText.Get(failed));
            return;
        }
        _kept = _marks.All;
        Remember(picture);
        Refresh();
        Say(UiText.Format("CaptureSaved", System.IO.Path.GetFileName(_saved)));
    }

    private void Pin()
    {
        if (Finished() is not { } picture) return;
        if (!_to.Pin(picture, Keepable)) { Say(UiText.Format("CapturePinLimit", PinnedCaptureWindow.Limit)); return; }
        _kept = _marks.All;
        Remember(picture);
        Say(UiText.Get("CapturePinned"));
    }

    /// <summary>Gives what just left the editor, marks applied, to screenshot history in place of this capture's earlier version.</summary>
    private void Remember(BitmapSource picture)
    {
        if (Keepable && _to.Keep is { } keep) _inHistory = keep(picture, _inHistory);
    }

    /// <summary>Shows the marks as they are now; false when they could not be drawn and the earlier picture is still shown.</summary>
    private bool Refresh()
    {
        if (_picture is null) return false;
        try
        {
            _image.Source = _viewport is not null && _marks.All.Count == 0 ? _picture : Render(_picture, _marks.All);
        }
        catch (Exception ex) when (CaptureFile.Failed(ex))
        {
            Say(UiText.Get("CaptureRenderFailed"));
            return false;
        }
        _drawn = _marks.All;
        return true;
    }

    private void Say(string text)
    {
        _status.Text = "";   // the same words twice are still news
        ScreenReader.Announce(_status, text, polite: true);
    }

    // ---- keys ----

    /// <summary>The keys of the whole window. False leaves the key to the control that has it.</summary>
    internal bool Command(Key key, ModifierKeys modifiers)
    {
        // Also while text is typed: both finish it first. Ctrl+C is the text box's own then.
        if (modifiers == ModifierKeys.Control && key == Key.S) Save();
        else if (modifiers == ModifierKeys.Control && key == Key.P) Pin();
        else return Edit(key, modifiers);
        return true;
    }

    private bool Edit(Key key, ModifierKeys modifiers)
    {
        if (_typing is not null)
        {
            if (key == Key.Enter) CommitText();
            else if (key == Key.Escape) TakeBox();
            else return false;
            return true;
        }
        if (modifiers == ModifierKeys.Control && key == Key.C) Copy();
        else if (modifiers == ModifierKeys.Control && key == Key.Z) Undo(redo: false);
        else if (modifiers == ModifierKeys.Control && key == Key.Y || modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Z) Undo(redo: true);
        else if (modifiers != ModifierKeys.None) return false;
        else if (key is >= Key.D1 and <= Key.D6) Tool = (MarkKind)(key - Key.D1);
        else if (key is >= Key.NumPad1 and <= Key.NumPad6) Tool = (MarkKind)(key - Key.NumPad1);
        else if (key == Key.Escape && _from is not null) EndDrag();
        else if (key == Key.Escape) Close();
        else return false;
        return true;
    }

    /// <summary>The keys of the picture: arrows move, Enter or Space starts and ends a mark, Delete takes one off.</summary>
    internal bool OnPicture(Key key, ModifierKeys modifiers)
    {
        if (_typing is not null) return false;
        if (_viewport is not null && modifiers == ModifierKeys.None && key is Key.PageUp or Key.PageDown)
        {
            if (key == Key.PageUp) _viewport.PageUp();
            else _viewport.PageDown();
            return true;
        }
        var step = modifiers == ModifierKeys.Shift ? 1 : (modifiers == ModifierKeys.Control ? 48 : 8) * _unit;
        var move = key switch { Key.Left => new Vector(-step, 0), Key.Right => new Vector(step, 0), Key.Up => new Vector(0, -step), Key.Down => new Vector(0, step), _ => default };
        if (move == default && key is not (Key.Enter or Key.Space or Key.Delete)) return false;
        if (_viewport is { ExtentHeight: > 0, ViewportHeight: > 0 } viewport)
        {
            var ratio = _height / viewport.ExtentHeight;
            double top = viewport.VerticalOffset * ratio, visible = viewport.ViewportHeight * ratio;
            if (_at.Y < top || _at.Y >= top + visible) _at.Y = top + visible / 2;
        }
        _at = Inside(_at + move);
        Canvas.SetLeft(_cursor, _at.X - 9 * _unit);
        Canvas.SetTop(_cursor, _at.Y - 9 * _unit);
        _cursor.Visibility = Visibility.Visible;
        if (_viewport is not null) _cursor.BringIntoView();
        if (key == Key.Delete) RemoveAt(_at);
        else if (move != default) Drag(_at);
        else if (_from is not null) Release(_at);
        else
        {
            Press(_at);
            if (_from is not null) Say(UiText.Get("CaptureStarted"));
        }
        return true;
    }
}
