using Dockhaven.Services;

namespace Dockhaven.Models;

/// <summary>One result pinned under the Quick Search box. A settings file that holds it is cleaned by the property name "Target".</summary>
public sealed record QuickSearchPin(string Name, string Target);

/// <summary>Settings of "Quick Search pins and history". A missing record means no pins and no history.</summary>
public sealed record QuickSearchShelfSettings
{
    /// <summary>The pinned results, opened with Alt+1 to Alt+9.</summary>
    public IReadOnlyList<QuickSearchPin> Pins { get; init; } = [];

    /// <summary>Recent searches are written to their own file while this is on.</summary>
    public bool KeepHistory { get; init; }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public QuickSearchShelfSettings Clean()
    {
        var pins = QuickSearchPins.Clean(Pins);
        return ReferenceEquals(pins, Pins) ? this : this with { Pins = pins };
    }
}
