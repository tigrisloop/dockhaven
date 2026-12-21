using System.IO;
using System.Reflection;
using System.Windows;
using Dockhaven.Models;
using Dockhaven.Widgets;

namespace Dockhaven;

internal static partial class Checks
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private static void Call(object target, string method, params object?[] args)
    {
        var info = target.GetType().GetMethod(method, Any) ?? throw new InvalidOperationException($"{target.GetType().Name}.{method} is missing.");
        try { info.Invoke(target, args); }
        catch (TargetInvocationException e) { throw new InvalidOperationException($"{target.GetType().Name}.{method} threw {e.InnerException?.GetType().Name}: {e.InnerException?.Message}", e.InnerException); }
    }

    private static void Field(object target, string name, object? value) =>
        (target.GetType().GetField(name, Any) ?? throw new InvalidOperationException($"{target.GetType().Name}.{name} is missing.")).SetValue(target, value);

    /// <summary>Builds the new cards and panels that no other check opens: a throw in any of them would crash the dock on the first click.</summary>
    private static async Task CheckNewUi(App app, TextWriter log)
    {
        // Standby: open for a moment, then close.
        StandbyWindow.Open();
        await Task.Delay(2000);
        if (!StandbyWindow.IsOpen) throw new InvalidOperationException("Standby did not stay open.");
        StandbyWindow.Toggle();
        await Task.Delay(300);
        if (StandbyWindow.IsOpen) throw new InvalidOperationException("Standby did not close.");
        if (Application.Current.Windows.OfType<StandbyWindow>().Any()) throw new InvalidOperationException("A closed Standby window is still registered with the application.");
        log.WriteLine("PASS Standby opens and closes.");

        var temp = Directory.CreateTempSubdirectory("dh-newui");
        File.WriteAllBytes(Path.Combine(temp.FullName, "memo one.m4a"), [0]);
        var settings = new WidgetSettings { MemoFolder = temp.FullName, ReminderKind = "coffee", ReminderMinutes = 30, PinnedColors = ["#336699"], Colors = ["#336699", "#FFCC00"] };

        var reminder = new ReminderWidget { Current = settings };
        reminder.ApplySettings(settings);
        Call(reminder, "Build");
        log.WriteLine("PASS Coffee reminder card builds.");

        var colors = new ColorsWidget { Current = settings };
        colors.ApplySettings(settings);
        Field(colors, "_selected", "#336699");
        Field(colors, "_compare", "#FFCC00");
        Call(colors, "Build");
        log.WriteLine("PASS Colors card builds with a selected and a compared swatch.");

        var memo = new VoiceMemoWidget { Current = settings };
        memo.ApplySettings(settings);
        Call(memo, "Build");
        Field(memo, "_renaming", Path.Combine(temp.FullName, "memo one.m4a"));
        Call(memo, "Build");
        log.WriteLine("PASS Voice memo card builds, with the rename row.");

        var currency = new CurrencyWidget { Current = settings };
        currency.ApplySettings(settings);
        Field(currency, "_picking", 1);
        Call(currency, "Rebuild");
        Field(currency, "_picking", 0);
        Field(currency, "_ownRate", true);
        Call(currency, "Rebuild");
        log.WriteLine("PASS Currency card builds, picker and own rate.");

        var quiet = settings with { QuietSchedule = true, QuietMode = true, NotificationStyle = "line" };
        NotificationCenter.Settings = () => quiet;
        Call(NotificationCenter.Shared, "Options");
        log.WriteLine("PASS Notification options build with the schedule on.");

        Call(ControlCenter.Shared, "Build");
        log.WriteLine("PASS Control Center builds (quiet and standby tiles).");

        if (app.FeatureDock is { } dock)
        {
            Call(dock, "ShowDockMenu", System.Windows.Controls.Primitives.PlacementMode.MousePoint, null);
            await Task.Delay(300);
            log.WriteLine("PASS Dock menu builds.");
        }
        temp.Delete(true);
    }
}
