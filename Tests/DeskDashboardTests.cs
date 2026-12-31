using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Dockhaven.DesktopWidgets;
using Dockhaven.DesktopWidgets.Kinds;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The dashboard's window, built without ever being shown, and the second views in it.</summary>
[Collection("UiText")]
public sealed class DeskDashboardTests
{
    private static readonly DashScreen Laptop = new("laptop", new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040), 1, Primary: true);

    private static void Run(Action body) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var (read, write) = (Desk.Settings, Desk.UpdateSettings);
        var widgets = new WidgetSettings();
        Desk.Settings = () => widgets;
        Desk.UpdateSettings = change => widgets = change(widgets);
        try { body(); }
        finally
        {
            (Desk.Settings, Desk.UpdateSettings) = (read, write);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    private static DeskItem Item(string kind, double x = 32, double y = 96, DeskSize size = DeskSize.Small) =>
        new() { Kind = kind, Size = size, X = x, Y = y, PixelPosition = true };

    private sealed class Spy : DeskWidget
    {
        public int Attached, Detached, Disposed;
        public override TimeSpan? Interval => TimeSpan.FromHours(1);
        public override FrameworkElement Build() => new TextBlock { Text = "spy" };
        protected override void OnAttach() => Attached++;
        protected override void OnDetach() => Detached++;
        public override void Dispose() { Disposed++; base.Dispose(); }
    }

    private static DeskKind SpyKind(List<Spy> made) => new("spy", DeskCategory.Tools, "Casus", "Spy", "", "", "جاسوس", "",
        [DeskSize.Small], DeskSize.Small, () => { var spy = new Spy(); made.Add(spy); return spy; });

    private static DeskDashboardWindow Window(IReadOnlyList<DeskItem> items, List<DeskItem>? changed = null,
        Func<IReadOnlyList<DashScreen>>? screens = null, Func<string, DeskKind?>? find = null, List<nint>? given = null) =>
        // No real window is asked or activated: 77 stands for the window that was in front.
        new(items, screens ?? (() => [Laptop]), "laptop", item => changed?.Add(item), () => { }, find,
            () => given is null ? 0 : 77, window => given?.Add(window));

    private static IEnumerable<T> All<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T self) yield return self;
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            foreach (var deeper in All<T>(child)) yield return deeper;
    }

    private sealed class Host(DeskItem item) : IDeskHost
    {
        public DeskItem Item => item;
        public bool IsLive => true;
        public int Saved, Built;
        public FrameworkElement? View;
        public DeskWidget? Widget;
        public void Save() => Saved++;
        public void Rebuild() { Built++; View = Widget!.Build(); }
        public void FocusInput(IInputElement element) { }
    }

    private static Host Desktop(DeskItem item)
    {
        var host = new Host(item);
        host.Widget = DeskCatalog.Find(item.Kind)!.Create();
        host.Widget.Host = host;
        host.Rebuild();
        return host;
    }

    [Fact]
    public void EveryPlacedWidgetHasACardAndNothingSavedIsTouched() => Run(() =>
    {
        var items = new[] { Item("analog", 400, 96), Item("date"), Item("a-kind-of-another-version") };
        var changed = new List<DeskItem>();
        var window = Window(items, changed);
        Assert.Equal(["date", "analog"], window.Cards.Select(card => card.Item.Kind)); // as they stand, not as they were added
        Assert.Equal(DeskCatalog.Find("date")!.Name, AutomationProperties.GetName(window.Cards[0]));
        Assert.All(window.Cards, card => Assert.True(card.Focusable && card.IsTabStop)); // Tab stops on the widget itself
        window.Close();
        Assert.Equal((400, 96, DeskSize.Small), (items[0].X, items[0].Y, items[0].Size));
        Assert.Empty(changed);
    });

    [Fact]
    public void ClosingDetachesAndDisposesEveryView() => Run(() =>
    {
        var made = new List<Spy>();
        var kind = SpyKind(made);
        var window = Window([Item("spy"), Item("spy", 400)], find: _ => kind);
        Assert.All(made, spy => Assert.Equal((1, 0), (spy.Attached, spy.Detached)));
        window.Close();
        Assert.All(made, spy => Assert.Equal((1, 1, 1), (spy.Attached, spy.Detached, spy.Disposed)));
        Assert.All(window.Cards, card => Assert.False(card.IsLive));
    });

    [Fact]
    public void ThereIsNeverMoreThanOneAndTheShortcutClosesIt() => Run(() =>
    {
        var created = 0;
        var dashboard = new DeskDashboard(() => { created++; return Window([Item("date")]); }, show: false);
        Assert.False(dashboard.IsOpen);
        dashboard.Open();
        dashboard.Open();
        Assert.Equal((1, true), (created, dashboard.IsOpen));
        dashboard.Toggle();
        Assert.False(dashboard.IsOpen);
        dashboard.Toggle();
        Assert.Equal((2, true), (created, dashboard.IsOpen));
        dashboard.Close();
        dashboard.Close();
        Assert.False(dashboard.IsOpen);
    });

    [Fact]
    public void ClosingDuringTheOpeningLeavesNothingBehind() => Run(() =>
    {
        var made = new List<Spy>();
        var kind = SpyKind(made);
        var dashboard = new DeskDashboard(() => Window([Item("spy")], find: _ => kind), show: false);
        dashboard.Open();
        var window = dashboard.Window!;
        dashboard.Toggle(); // before anything queued for the opening has run
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
        Assert.False(dashboard.IsOpen);
        Assert.False(window.IsVisible);
        Assert.Equal((1, 1), (made.Single().Detached, made.Single().Disposed));
    });

    [Fact]
    public void ADisplayChangeWhileOpenPlacesTheCardsAgain() => Run(() =>
    {
        IReadOnlyList<DashScreen> screens = [Laptop];
        var window = Window([Item("date", 1600, 800)], screens: () => screens);
        Assert.Equal(new Point(1600, 800), window.Cards[0].Place.TopLeft);
        screens = [new DashScreen("other", new Rect(0, 0, 1280, 720), new Rect(0, 0, 1280, 680), 1, Primary: true)];
        window.DisplaysChanged();
        Assert.True(new Rect(0, 0, 1280, 680).Contains(window.Cards[0].Place));
        Assert.Equal(window.Cards[0].Place.X, Canvas.GetLeft(window.Cards[0]));
        screens = []; // every display gone for a moment
        window.DisplaysChanged();
        window.Close();
        window.DisplaysChanged();
    });

    [Fact]
    public void EscapeLeavesATextFieldFirstAndThenCloses() => Run(() =>
    {
        var dashboard = new DeskDashboard(() => Window([Item("notes")]), show: false);
        dashboard.Open();
        var window = dashboard.Window!;
        window.Escape(All<TextBox>(window.Cards[0]).Single());
        Assert.True(dashboard.IsOpen);
        window.Escape(window.Cards[0]);
        Assert.False(dashboard.IsOpen);
    });

    [Fact]
    public void WithNoWidgetPlacedItSaysSo() => Run(() =>
    {
        var added = 0;
        var window = new DeskDashboardWindow([], () => [Laptop], "laptop", _ => { }, () => added++);
        Assert.Contains(All<TextBlock>(window), text => text.Text == UiText.Get("DeskDashboardEmpty"));
        var add = All<DeskButton>(window).Single();
        ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(add).GetPattern(PatternInterface.Invoke)).Invoke();
        Assert.Equal(1, added);
    });

    [Fact]
    public void ANoteShowsTheSameTextInBothViewsAtOnce() => Run(() =>
    {
        var item = Item("notes");
        item.Options["text"] = "milk";
        var desktop = Desktop(item);
        var changed = new List<DeskItem>();
        var window = Window([item], changed);
        var here = All<TextBox>(window.Cards[0]).Single();
        var there = All<TextBox>(desktop.View!).Single();
        here.Text = "milk and bread";
        Assert.Equal("milk and bread", there.Text);
        Assert.Equal("milk and bread", item.Options["text"]); // before any delay
        window.Close(); // the delayed save is not lost
        Assert.Same(item, Assert.Single(changed));
        there.Text = "eggs";
        Assert.Equal("milk and bread", here.Text); // the closed view hears nothing
        desktop.Widget!.Dispose();
    });

    [Fact]
    public void ANewTaskBeingTypedIsInBothViewsAndIsNotLost() => Run(() =>
    {
        var item = Item("todo", size: DeskSize.Medium);
        var desktop = Desktop(item);
        var window = Window([item]);
        All<TextBox>(window.Cards[0]).Single().Text = "call the bank";
        Assert.Equal("call the bank", All<TextBox>(desktop.View!).Single().Text);
        window.Close();
        desktop.Rebuild();
        Assert.Equal("call the bank", All<TextBox>(desktop.View!).Single().Text);
        desktop.Widget!.Dispose();
    });

    [Fact]
    public void ADraftIsAlsoShownWhereThereWasNoFieldForIt() => Run(() =>
    {
        var item = Item("todo", size: DeskSize.Small);
        var desktop = Desktop(item);
        Assert.Empty(All<TextBox>(desktop.View!));
        item.Draft = "water the plants";
        item.RaiseTyped(new object());
        Assert.Equal("water the plants", All<TextBox>(desktop.View!).Single().Text);
        desktop.Widget!.Dispose();
    });

    [Fact]
    public void TheStopwatchRunsOnceForBothViews() => Run(() =>
    {
        var item = Item("stopwatch", size: DeskSize.Strip);
        var desktop = Desktop(item);
        var window = Window([item]);
        var start = All<DeskButton>(window.Cards[0]).Last();
        ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(start).GetPattern(PatternInterface.Invoke)).Invoke();
        Assert.True(Stopwatches.Find(item.Id)!.IsRunning);
        window.Close();
        Assert.True(Stopwatches.Find(item.Id)!.IsRunning); // closing the dashboard stops nothing
        desktop.Widget!.Removed();
        Assert.Null(Stopwatches.Find(item.Id));
        desktop.Widget.Dispose();
    });

    [Fact]
    public void TheSecondViewOfAReminderNeverRingsOfItsOwn() => Run(() =>
    {
        var item = Item("reminder", size: DeskSize.Strip);
        var desktop = Desktop(item);
        var window = Window([item]);
        Assert.True(((ReminderWidget)desktop.Widget!).Armed);
        Assert.False(((ReminderWidget)window.Cards[0].Widget).Armed);
        window.Close();
        desktop.Widget.Dispose();
    });

    [Fact]
    public void EveryButtonOfEveryKindCanBeReachedAndHasAName() => Run(() =>
    {
        Desk.UpdateSettings(settings => settings with { Todos = [new TodoItem("Call the bank")] });
        // Built, not attached: attaching every kind would start its readings (network, sign-ins, devices).
        foreach (var kind in DeskCatalog.All)
            foreach (var size in kind.Sizes)
            {
                var view = Desktop(Item(kind.Id, size: size));
                foreach (var button in All<DeskButton>(view.View!))
                {
                    Assert.True(button.Focusable, kind.Id);
                    Assert.False(string.IsNullOrWhiteSpace(UIElementAutomationPeer.CreatePeerForElement(button).GetName()), $"{kind.Id} {size}");
                }
                view.Widget!.Dispose();
            }
    });

    [Fact]
    public void AButtonIsPressedWithTheKeyboard() => Run(() =>
    {
        var clicks = 0;
        var button = new DeskButton(new TextBlock { Text = "Go" }, () => clicks++);
        Assert.Equal("Go", UIElementAutomationPeer.CreatePeerForElement(button).GetName());
        using var source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("test") { WindowStyle = 0 });
        foreach (var key in new[] { Key.Enter, Key.Space, Key.A })
            button.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
        Assert.Equal(2, clicks);
    });

    [Fact]
    public void ThePreviewsOfTheWidgetGalleryStayOutOfTheKeyboardsWay() => Run(() =>
    {
        using var preview = new DeskGallery.PreviewHost(DeskCatalog.Find("stopwatch")!, DeskSize.Strip);
        Assert.Equal(KeyboardNavigationMode.None, KeyboardNavigation.GetTabNavigation(preview.Card));
        Assert.Equal(KeyboardNavigationMode.None, KeyboardNavigation.GetDirectionalNavigation(preview.Card));
    });

    [Fact]
    public void ADialogOfTheDashboardDoesNotCloseIt()
    {
        // 30 is a dialog of a dialog of the dashboard (10); 40 is somebody else's window.
        static nint OwnerOf(nint window) => window == 30 ? 20 : window == 20 ? 10 : 0;
        Assert.True(DeskDashboardWindow.BelongsTo(10, 10, OwnerOf));
        Assert.True(DeskDashboardWindow.BelongsTo(30, 10, OwnerOf));
        Assert.False(DeskDashboardWindow.BelongsTo(40, 10, OwnerOf));
        Assert.False(DeskDashboardWindow.BelongsTo(0, 10, OwnerOf));
    }

    [Fact]
    public void EscADimClickAndTheShortcutGiveTheFocusBack() => Run(() =>
    {
        var given = new List<nint>();
        var dashboard = new DeskDashboard(() => Window([Item("date")], given: given), show: false);

        dashboard.Open();
        dashboard.Window!.Escape(dashboard.Window.Cards[0]);
        Assert.Equal([77], given);

        dashboard.Open();
        var dim = (UIElement)dashboard.Window!.Content;
        foreach (var routed in new[] { Mouse.MouseDownEvent, Mouse.MouseUpEvent })
            dim.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = routed });
        Assert.False(dashboard.IsOpen);
        Assert.Equal([77, 77], given);

        dashboard.Open();
        dashboard.Toggle();
        Assert.Equal([77, 77, 77], given);

        dashboard.Open();
        dashboard.Close(); // closed for something else that comes to the front: nothing is given back
        Assert.Equal(3, given.Count);
    });

    [Fact]
    public void ARefusedForegroundClosesIt() => Run(() =>
    {
        var given = new List<nint>();
        var dashboard = new DeskDashboard(() => Window([Item("date")], given: given), show: false);
        dashboard.Open();
        dashboard.Window!.TakeKeyboard(_ => true);
        Assert.True(dashboard.IsOpen);
        dashboard.Window.TakeKeyboard(_ => false);
        Assert.False(dashboard.IsOpen);
        Assert.Empty(given); // it never had the front
    });

    [Fact]
    public void TheTogglesListenOnlyWhileTheyAreAttached() => Run(() =>
    {
        var (radios, ready) = (TogglesWidget.Radios, TogglesWidget.Ready);
        TogglesWidget.Radios = new Dockhaven.Services.Widgets.RadioControls();
        TogglesWidget.Ready = new TaskCompletionSource().Task; // Windows has not answered yet
        try
        {
            var host = new Host(Item("toggles"));
            var widget = host.Widget = DeskCatalog.Find("toggles")!.Create();
            widget.Host = host;
            object? Listeners() => typeof(Dockhaven.Services.Widgets.RadioControls)
                .GetField("Changed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(TogglesWidget.Radios);
            widget.Attach();
            Assert.NotNull(Listeners());
            widget.Dispose(); // closed before the answer
            Assert.Null(Listeners());
        }
        finally { (TogglesWidget.Radios, TogglesWidget.Ready) = (radios, ready); }
    });

    [Fact]
    public void TheDashboardHasItsRowInTheShortcutTable()
    {
        var row = ShortcutActions.ById("dashboard")!;
        Assert.True(row.FullDockOnly);
        Assert.Null(row.Default);
    }
}
