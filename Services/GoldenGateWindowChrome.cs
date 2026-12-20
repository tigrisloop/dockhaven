using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shell;

namespace Dockhaven.Services;

internal static class GoldenGateWindowChrome
{
    internal static void Register() =>
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(Apply));

    private static void Apply(object sender, RoutedEventArgs args)
    {
        if (sender is not Window window || !ReferenceEquals(window, args.OriginalSource)
            || window.WindowStyle == WindowStyle.None
            || window.AllowsTransparency || window.Content is not UIElement content) return;

        var resize = window.ResizeMode;
        window.WindowStyle = WindowStyle.None;
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 36,
            ResizeBorderThickness = resize is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip ? new Thickness(6) : new Thickness(0),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false
        });
        var root = new DockPanel();
        var header = new DockPanel { Height = 36, LastChildFill = true, Margin = new Thickness(8, 0, 8, 0) };
        var controls = CreateControls(window);
        DockPanel.SetDock(controls, Dock.Right);
        header.Children.Add(controls);
        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(Window.Title)) { Source = window });
        header.Children.Add(title);
        DockPanel.SetDock(header, Dock.Top);
        window.Content = null;
        root.Children.Add(header);
        root.Children.Add(content);
        window.Content = root;
    }

    internal static StackPanel CreateControls(Window window)
    {
        var resize = window.ResizeMode;
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        WindowChrome.SetIsHitTestVisibleInChrome(controls, true);
        Add("CaptionButton", "Minimize", "\uE921", () => SystemCommands.MinimizeWindow(window), resize != ResizeMode.NoResize);
        Add("MaximizeCaptionButton", "Maximize", null, () =>
        {
            if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
            else SystemCommands.MaximizeWindow(window);
        }, resize is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip);
        Add("CloseCaptionButton", "Close", "\uE8BB", window.Close, true);
        return controls;

        void Add(string style, string name, string? glyph, Action action, bool enabled)
        {
            var button = new Button { IsEnabled = enabled };
            button.SetResourceReference(FrameworkElement.StyleProperty, style);
            if (glyph is not null) button.Content = glyph;
            if (style != "MaximizeCaptionButton")
            {
                button.ToolTip = UiText.Get(name);
                AutomationProperties.SetName(button, UiText.Get(name));
            }
            button.Click += (_, _) => action();
            controls.Children.Add(button);
        }
    }
}
