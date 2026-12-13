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
    private ProgressBar? _transferBar;
    private Popup? _transferPopup;

    private static string StateText(TransferState state) => state switch
    {
        TransferState.Preparing => L("Hazırlanıyor…", "Preparing…", "جارٍ التحضير…"),
        TransferState.Working => L("Çalışıyor…", "Working…", "جارٍ العمل…"),
        TransferState.Done => L("Bitti", "Done", "تم"),
        TransferState.Canceled => L("İptal edildi", "Canceled", "أُلغي"),
        TransferState.Partial => L("Kısmen tamamlandı", "Partly completed", "اكتمل جزئيًا"),
        _ => L("Başarısız", "Failed", "فشل")
    };

    private static string ItemsText(TransferProgress job) =>
        string.Format(L("{0} öğe", "{0} items", "{0} عنصر"), job.ItemsTotal);

    /// <summary>Builds the strip, hidden until a transfer exists, and listens for changes until the window closes.</summary>
    private FrameworkElement BuildTransferStrip()
    {
        _transferText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5 };
        _transferText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        // The shell reports only an aggregate outcome, so the bar stays indeterminate while a request is working.
        _transferBar = new ProgressBar { Width = 96, Height = 6, IsIndeterminate = true, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_transferBar);
        row.Children.Add(_transferText);
        _transferStrip = new Button { Content = row, Padding = new Thickness(8, 0, 8, 0), Visibility = Visibility.Collapsed, Cursor = Cursors.Hand, Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0) };
        AutomationProperties.SetName(_transferStrip, L("Aktarımlar", "Transfers", "عمليات النقل"));
        _transferPopup = new Popup { PlacementTarget = _transferStrip, Placement = PlacementMode.Top, StaysOpen = false, AllowsTransparency = true };
        _transferStrip.Click += (_, _) => { BuildTransferList(); _transferPopup.IsOpen = !_transferPopup.IsOpen; };
        Action<TransferProgress> refresh = _ => Dispatcher.BeginInvoke(RefreshTransferStrip);
        TransferList.Changed += refresh;
        TransferList.Removed += refresh;
        Closed += (_, _) => { TransferList.Changed -= refresh; TransferList.Removed -= refresh; };
        RefreshTransferStrip();
        return _transferStrip;
    }

    private void RefreshTransferStrip()
    {
        if (_transferStrip is null || _transferText is null || _transferBar is null) return;
        var jobs = TransferList.Jobs;
        if (jobs.Count == 0) { _transferStrip.Visibility = Visibility.Collapsed; _transferPopup!.IsOpen = false; return; }
        var latest = jobs.OrderByDescending(job => job.StartedAt).First();
        var active = jobs.Count(job => job.IsActive);
        _transferStrip.Visibility = Visibility.Visible;
        _transferBar.Visibility = active > 0 ? Visibility.Visible : Visibility.Collapsed;
        _transferText.Text = active > 1 ? string.Format(L("{0} aktarım çalışıyor", "{0} transfers working", "{0} عمليات نقل قيد العمل"), active)
            : $"{StateText(latest.State)}  ·  {ItemsText(latest)}";
        if (_transferPopup!.IsOpen) BuildTransferList();
    }

    private void BuildTransferList()
    {
        var panel = new StackPanel { Margin = new Thickness(12) };
        foreach (var job in TransferList.Jobs.OrderByDescending(job => job.StartedAt))
        {
            var first = Path.GetFileName(Path.TrimEndingDirectorySeparator(job.Sources[0]));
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
