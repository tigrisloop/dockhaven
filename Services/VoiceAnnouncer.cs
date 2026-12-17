using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Dockhaven.Services;

/// <summary>Says a short message to a screen reader (Narrator) without moving focus: a hidden live region that is read when its text changes.</summary>
internal static class VoiceAnnouncer
{
    private static TextBlock? _region;

    internal static void Say(string message)
    {
        if (Application.Current?.MainWindow is not { } window) return;
        _region ??= Create();
        _region.Text = message;
        AutomationProperties.SetName(_region, message);
        (UIElementAutomationPeer.FromElement(_region) ?? UIElementAutomationPeer.CreatePeerForElement(_region))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static TextBlock Create()
    {
        var block = new TextBlock { Width = 1, Height = 1, Opacity = 0, IsHitTestVisible = false };
        AutomationProperties.SetLiveSetting(block, AutomationLiveSetting.Assertive);
        if (Application.Current.MainWindow?.Content is Panel panel) panel.Children.Add(block);
        return block;
    }
}
