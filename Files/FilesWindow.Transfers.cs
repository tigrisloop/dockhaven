using System.IO;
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
        // The shell reports only an aggregate outcome, so the strip is text only: no percentage and no moving bar.
        _transferStrip = new Button { Content = _transferText, Padding = new Thickness(8, 0, 8, 0), Visibility = Visibility.Collapsed, Cursor = Cursors.Hand, Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0) };
        AutomationProperties.SetName(_transferStrip, Dockhaven.Services.UiText.Get("FilesTransferTitle"));
        _transferPopup = new Popup { PlacementTarget = _transferStrip, Placement = PlacementMode.Top, StaysOpen = false, AllowsTransparency = true };
        // An outside click closes the popup before this runs, so a click on the strip always (re)opens the list.
        _transferStrip.Click += (_, _) => { BuildTransferList(); _transferPopup.IsOpen = true; };
        Action<TransferProgress> refresh = _ => Dispatcher.BeginInvoke(RefreshTransferStrip);
        TransferList.Changed += refresh;
        TransferList.Removed += refresh;
        Closed += (_, _) => { TransferList.Changed -= refresh; TransferList.Removed -= refresh; };
        RefreshTransferStrip();
        return _transferStrip;
    }

    private void RefreshTransferStrip()
    {
        if (_transferStrip is null || _transferText is null) return;
        var jobs = TransferList.Jobs;
        if (jobs.Count == 0) { _transferStrip.Visibility = Visibility.Collapsed; _transferPopup!.IsOpen = false; return; }
        // While something is still running, show the newest running transfer, not a short one that just finished.
        var latest = jobs.Where(job => job.IsActive).OrderByDescending(job => job.StartedAt).FirstOrDefault()
            ?? jobs.OrderByDescending(job => job.StartedAt).First();
        var active = jobs.Count(job => job.IsActive);
        _transferStrip.Visibility = Visibility.Visible;
        _transferText.Text = active > 1 ? string.Format(Dockhaven.Services.UiText.Get("FilesTransferActive"), active)
            : $"{StateText(latest.State)}  ·  {ItemsText(latest)}";
        if (_transferPopup!.IsOpen) BuildTransferList();
    }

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
            var detail = new TextBlock { Text = ItemsText(job), FontSize = 11, Margin = new Thickness(0, 0, 0, 8) };
            detail.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            panel.Children.Add(detail);
        }
        var border = new Border { Child = panel, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
        border.SetResourceReference(Border.BackgroundProperty, "WidgetPopupFill");
        border.SetResourceReference(Border.BorderBrushProperty, "MenuDivider");
        _transferPopup!.Child = border;
    }
}
