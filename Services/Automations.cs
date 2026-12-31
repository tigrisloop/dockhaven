using System.Text.Json.Nodes;
using Dockhaven.Models;

namespace Dockhaven.Services;

[Flags]
internal enum AutomationSource { None = 0, Clock = 1, Apps = 2, Display = 4, Focus = 8, Usb = 16, Prayer = 32, Resume = 64, Session = 128 }

internal sealed record AutomationReadings(DateTime Now, bool Clock = false, IReadOnlyCollection<string>? Displays = null, string? Wifi = null,
    int? Battery = null, Func<string, bool>? AppOpen = null, bool? Focusing = null, IReadOnlyDictionary<string, TimeSpan>? Prayers = null);

internal sealed record AutomationFire(AutomationRule Rule, bool Loop);

internal sealed record AutomationRun(DateTime At, string Rule, string Result);

internal interface IAutomationEffects
{
    string Profile(string name);
    string Theme(AppTheme theme);
    string Workspace(string id);
    string Volume(float level);
    string Awake(int? minutes);
    string Launch(string target);
}

internal static class Automations
{
    internal const int MaxRules = 32;
    internal static AutomationsSettings Clean(AutomationsSettings settings) => throw new NotImplementedException();
    internal static IReadOnlyList<AutomationRule> Active(AutomationsSettings? settings) => throw new NotImplementedException();
    internal static AutomationSource Needs(IReadOnlyList<AutomationRule> rules) => throw new NotImplementedException();
    internal static bool UsbWanted(bool banners, AutomationsSettings? settings) => throw new NotImplementedException();
    internal static string Run(AutomationRule rule, IAutomationEffects effects) => throw new NotImplementedException();
    internal static void SwitchOff(JsonNode? settings, JsonNode? mine) => throw new NotImplementedException();
}

internal sealed class AutomationEngine
{
    internal void Resumed(DateTime now) => throw new NotImplementedException();
    internal IReadOnlyList<AutomationFire> Step(IReadOnlyList<AutomationRule> rules, AutomationReadings readings) => throw new NotImplementedException();
    internal IReadOnlyList<AutomationFire> Arrived(IReadOnlyList<AutomationRule> rules, UsbKind kind, DateTime now) => throw new NotImplementedException();
}

internal sealed class AutomationLog
{
    internal const int Max = 50;
    internal event Action? Changed;
    internal IReadOnlyList<AutomationRun> Recent => throw new NotImplementedException();
    internal void Add(AutomationRun run) => throw new NotImplementedException();
    internal void Clear() => throw new NotImplementedException();
}
