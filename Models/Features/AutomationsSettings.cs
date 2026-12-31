using Dockhaven.Services;

namespace Dockhaven.Models;

/// <summary>
/// One automation: "when <paramref name="Trigger"/> <paramref name="Value"/>, do <paramref name="Action"/> <paramref name="Argument"/>".
/// <paramref name="Imported"/>: it came from a backup and was switched off there.
/// </summary>
public sealed record AutomationRule(string Id, string Name, string Trigger, string Value, string Action, string Argument, bool On = false, bool Imported = false);

/// <summary>Settings of "Automations". A missing record means the feature is off.</summary>
public sealed record AutomationsSettings
{
    public IReadOnlyList<AutomationRule>? Rules { get; init; }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public AutomationsSettings Clean() => Automations.Clean(this);
}
