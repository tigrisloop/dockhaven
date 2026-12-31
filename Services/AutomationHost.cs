using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>Everything the host asks of Windows and the dock, so a test can stand in for all of it.</summary>
internal interface IAutomationPlatform : IAutomationEffects
{
    DateTime Now { get; }
    bool Locked { get; }
    bool FullScreen { get; }
    AutomationsSettings? Settings { get; }
    AutomationReadings Read(IReadOnlyList<AutomationRule> rules, AutomationSource sources, DateTime now);
    IDisposable Watch(AutomationSource source, Action<UsbKind?> signal);
    IDisposable After(TimeSpan wait, Action then);
    void UsbNeedChanged();
}

internal sealed class AutomationHost : IDisposable
{
    public AutomationHost(IAutomationPlatform platform) { }
    internal AutomationLog Log { get; } = new();
    internal void Sync() => throw new NotImplementedException();
    public void Dispose() { }
}
