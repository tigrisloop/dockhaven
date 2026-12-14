using System.Globalization;
using System.IO;
using System.Windows.Threading;
using Dockhaven.Services;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using static Dockhaven.Files.FileKinds;

namespace Dockhaven.Files;

/// <summary>The copy and move strip at the right end of the status line, and the list it opens.</summary>
internal sealed partial class FilesWindow
{
    private Button? _transferStrip;
    private TextBlock? _transferText;
    private Popup? _transferPopup;
    private ProgressBar? _transferBar;
    private readonly DispatcherTimer _transferRefresh = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private static string StateText(TransferState state) => Dockhaven.Services.UiText.Get(state switch
    {
        TransferState.Preparing => "FilesTransferPreparing",
        TransferState.Working => "FilesTransferWorking",
        TransferState.Done => "FilesTransferDone",
        TransferState.Canceled => "FilesTransferCanceled",
        TransferState.Partial => "FilesTransferPartial",
        _ => "FilesTransferFailed"
    });

    private static string ItemsText(TransferProgress job) =>
        string.Format(Dockhaven.Services.UiText.Get("FilesTransferItems"), job.ItemsTotal);

    /// <summary>Builds the strip, hidden until a transfer exists, and listens for changes until the window closes.</summary>
    private FrameworkElement BuildTransferStrip()
    {
        _transferText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5 };
        _transferText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        _transferBar = new ProgressBar { Width = 120, Height = 5, Margin = new Thickness(0, 0, 8, 0),
            Maximum = 1, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { _transferBar, _transferText } };
        _transferStrip = new Button { Content = row, Padding = new Thickness(8, 0, 8, 0), Visibility = Visibility.Collapsed, Cursor = Cursors.Hand, Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0) };
        AutomationProperties.SetName(_transferStrip, Dockhaven.Services.UiText.Get("FilesTransferTitle"));
        _transferPopup = new Popup { PlacementTarget = _transferStrip, Placement = PlacementMode.Top, StaysOpen = false, AllowsTransparency = true };
        // An outside click closes the popup before this runs, so a click on the strip always (re)opens the list.
        _transferStrip.Click += (_, _) => { BuildTransferList(); _transferPopup.IsOpen = true; };
        Action<TransferProgress> refresh = _ => Dispatcher.BeginInvoke(RefreshTransferStrip);
        TransferList.Changed += refresh;
        TransferList.Removed += refresh;
        _transferRefresh.Tick += (_, _) => RefreshTransferStrip();
        Closed += (_, _) => { _transferRefresh.Stop(); TransferList.Changed -= refresh; TransferList.Removed -= refresh; };
        RefreshTransferStrip();
        return _transferStrip;
    }

    private void RefreshTransferStrip()
    {
        _transferRefresh.Stop();
        if (_transferStrip is null || _transferText is null || _transferBar is null) return;
        var jobs = TransferList.Jobs;
        if (jobs.Count == 0) { _transferStrip.Visibility = Visibility.Collapsed; _transferPopup!.IsOpen = false; return; }
        // While something is still running, show the newest running transfer, not a short one that just finished.
        var latest = jobs.Where(job => job.IsActive).OrderByDescending(job => job.StartedAt).FirstOrDefault()
            ?? jobs.OrderByDescending(job => job.StartedAt).First();
        var active = jobs.Count(job => job.IsActive);
        _transferStrip.Visibility = Visibility.Visible;
        _transferText.Text = active > 1 ? string.Format(Dockhaven.Services.UiText.Get("FilesTransferActive"), active)
            : $"{StateText(latest.State)}  ·  {ItemsText(latest)}";
        var work = latest.WorkFraction;
        var age = DateTime.UtcNow - latest.StartedAt;
        var complete = latest.State == TransferState.Done && latest.EndedAt is { } ended && DateTime.UtcNow - ended < TimeSpan.FromSeconds(1);
        var showProgress = latest.UsesCom && latest.IsActive && age >= TimeSpan.FromMilliseconds(400);
        _transferBar.Visibility = showProgress ? Visibility.Visible : Visibility.Collapsed;
        _transferBar.IsIndeterminate = showProgress && work is null && SystemParameters.ClientAreaAnimation &&
            !SystemParameters.HighContrast && !PowerSaver.Active &&
            (Application.Current as App)?.FeaturePreferences.Current.Animate != false;
        _transferBar.Value = work ?? 0;
        if (showProgress && work is { } fraction) _transferText.Text += $"  ·  {PercentText(fraction)}";
        if (complete && latest.UsesCom) _transferText.Text += "  ✓";
        if ((latest.UsesCom && latest.IsActive && !showProgress) || (latest.UsesCom && complete)) _transferRefresh.Start();
        AutomationProperties.SetName(_transferStrip, $"{UiText.Get("FilesTransferTitle")} · {_transferText.Text}");
        if (_transferPopup!.IsOpen) BuildTransferList();
    }

    private static string PercentText(double fraction) =>
        TimeFormat.Digits(fraction.ToString("P0", CultureInfo.GetCultureInfo(UiText.Get("CultureName"))));

    private void BuildTransferList()
    {
        var panel = new StackPanel { Margin = new Thickness(12) };
        foreach (var job in TransferList.Jobs.OrderByDescending(job => job.StartedAt))
        {
            var firstPath = job.Sources.Count > 0 ? job.Sources[0] : "";
            var first = Path.GetFileName(Path.TrimEndingDirectorySeparator(firstPath));
            if (first.Length == 0) first = firstPath;
            var destination = Path.GetFileName(Path.TrimEndingDirectorySeparator(job.Destination));
            if (destination.Length == 0) destination = job.Destination;
            panel.Children.Add(new TextBlock { Text = $"{first} → {destination} · {StateText(job.State)}", TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360 });
            var progress = job.IsActive && job.WorkFraction is { } value ? $"  ·  {PercentText(value)}" : "";
            var detail = new TextBlock { Text = ItemsText(job) + progress, FontSize = 11, Margin = new Thickness(0, 0, 0, 8) };
            detail.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            panel.Children.Add(detail);
        }
        var border = new Border { Child = panel, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
        border.SetResourceReference(Border.BackgroundProperty, "WidgetPopupFill");
        border.SetResourceReference(Border.BorderBrushProperty, "MenuDivider");
        _transferPopup!.Child = border;
    }
}
