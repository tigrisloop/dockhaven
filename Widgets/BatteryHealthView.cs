using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>The battery health view of the battery's card: wear, charge cycles, capacity over time and the maker's charge limit.</summary>
internal static class BatteryHealthView
{
    private const int Months = 6;

    /// <summary>The body under the header, once the report is there.</summary>
    internal static FrameworkElement Build(BatteryHealth health)
    {
        var root = new StackPanel();
        for (var i = 0; i < health.Batteries.Count; i++)
        {
            var battery = health.Batteries[i];
            if (health.Batteries.Count > 1) root.Children.Add(Heading(UiText.Format("BatteryHealthNumber", i + 1)));
            var none = UiText.Get("BatteryHealthNotReported");
            root.Children.Add(Row(UiText.Get("BatteryHealthWear"), Wear(battery)));
            root.Children.Add(Row(UiText.Get("BatteryHealthCycles"), battery.Cycles?.ToString(CultureInfo.InvariantCulture) ?? none));
            // A battery that reports shares has no watt-hours to show.
            if (battery.Relative) continue;
            root.Children.Add(Row(UiText.Get("BatteryHealthFull"), battery.Full is { } full ? WattHours(full) : none));
            root.Children.Add(Row(UiText.Get("BatteryHealthDesign"), battery.Design is { } design ? WattHours(design) : none));
        }

        if (health.History.Count > 0) AddHistory(root, health);

        root.Children.Add(Heading(UiText.Get("BatteryHealthLimit")));
        root.Children.Add(Wrapped(UiText.Get("BatteryTipWhy"), 11.5, "TextSecondary"));
        var tip = Wrapped(UiText.Get(BatteryReport.TipKey(health.Maker)), 12, "TextPrimary");
        tip.Margin = new Thickness(0, 4, 0, 0);
        root.Children.Add(tip);
        return root;
    }

    /// <summary>What a screen reader is told when the report is there: the title and the wear of each battery.</summary>
    internal static string Summary(BatteryHealth health) =>
        $"{UiText.Get("BatteryHealthTitle")}. {UiText.Get("BatteryHealthWear")}: {string.Join(", ", health.Batteries.Select(Wear))}";

    private static string Wear(BatteryCell battery) =>
        battery.Wear is { } wear ? UiText.Percent(wear) : UiText.Get("BatteryHealthNotReported");

    /// <summary>The newest months first, each with its share of the capacity the battery had when new.</summary>
    private static void AddHistory(StackPanel root, BatteryHealth health)
    {
        root.Children.Add(Heading(UiText.Get("BatteryHealthHistory")));
        var only = health.Batteries.Count == 1 ? health.Batteries[0] : null;
        var relative = health.Batteries.Any(b => b.Relative);
        foreach (var point in health.History.TakeLast(Months).Reverse())
        {
            var design = point.Design ?? only?.Design;
            double? share = design is { } d ? point.Full * 100.0 / d : null;
            var value = relative ? (share is { } s ? UiText.Percent(s) : UiText.Get("BatteryHealthNotReported")) : WattHours(point.Full);
            var month = Ui.Text(point.Date.ToString("yyyy-MM", CultureInfo.InvariantCulture), 11.5, brushKey: "TextSecondary");
            month.FlowDirection = FlowDirection.LeftToRight;
            month.Width = 56;
            var amount = Ui.Text(value, 11.5);
            amount.MinWidth = 56;
            amount.TextAlignment = TextAlignment.Right;
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            DockPanel.SetDock(month, Dock.Left);
            DockPanel.SetDock(amount, Dock.Right);
            row.Children.Add(month);
            row.Children.Add(amount);
            var bar = share is { } percent ? Ui.Bar(percent, 110, 6, Ui.Solid("#FF30D158")) : new Grid();
            // Beside the month, not centred in what the amount leaves: the amounts are not equally wide.
            bar.HorizontalAlignment = HorizontalAlignment.Left;
            bar.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(bar);
            root.Children.Add(row);
        }
    }

    private static string WattHours(int milliwattHours) =>
        UiText.Format("BatteryHealthWh", (milliwattHours / 1000.0).ToString("0.#", CultureInfo.InvariantCulture));

    private static TextBlock Heading(string text)
    {
        var block = Ui.Text(text, 12.5, FontWeights.SemiBold);
        block.Margin = new Thickness(0, 10, 0, 4);
        System.Windows.Automation.AutomationProperties.SetHeadingLevel(block, System.Windows.Automation.AutomationHeadingLevel.Level2);
        return block;
    }

    private static DockPanel Row(string label, string value)
    {
        var right = Ui.Text(value, 12, FontWeights.SemiBold);
        right.Margin = new Thickness(10, 0, 0, 0);
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);
        row.Children.Add(Ui.Text(label, 12, brushKey: "TextSecondary"));
        return row;
    }

    internal static TextBlock Wrapped(string text, double size, string brushKey)
    {
        var block = Ui.Text(text, size, brushKey: brushKey);
        block.TextWrapping = TextWrapping.Wrap;
        return block;
    }
}
