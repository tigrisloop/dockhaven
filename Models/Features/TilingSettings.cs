using System.Text.Json.Serialization;
using Dockhaven.Services.Tiling;

namespace Dockhaven.Models;

/// <summary>One display's tiling: the switch, the layout (a name of <see cref="TilingLayout"/>) and the gap in DIPs.</summary>
public sealed record TilingDisplay
{
    public bool Enabled { get; init; }
    public string Layout { get; init; } = nameof(TilingLayout.Bsp);
    public int Gap { get; init; } = 8;
}

/// <summary>Settings of "Tiling", by display key. A missing record means the feature is off.</summary>
public sealed record TilingSettings
{
    public const int MaxGap = 64;
    public Dictionary<string, TilingDisplay>? Displays { get; init; }

    /// <summary>Whether any display is switched on.</summary>
    [JsonIgnore] public bool On => Displays?.Values.Any(display => display?.Enabled == true) == true;

    /// <summary>The settings with one display changed.</summary>
    public TilingSettings With(string display, Func<TilingDisplay, TilingDisplay> change)
    {
        var displays = new Dictionary<string, TilingDisplay>(Displays ?? [], StringComparer.OrdinalIgnoreCase);
        displays[display] = change(displays.GetValueOrDefault(display) ?? new());
        return this with { Displays = displays };
    }

    /// <summary>What the host tiles: every switched-on display with its layout and gap.</summary>
    internal Dictionary<string, TilingChoice> Choices()
    {
        var choices = new Dictionary<string, TilingChoice>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, display) in Clean().Displays ?? [])
            if (display.Enabled) choices[key] = new(Enum.Parse<TilingLayout>(display.Layout), display.Gap);
        return choices;
    }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public TilingSettings Clean()
    {
        if (Displays is null) return this;
        var clean = new Dictionary<string, TilingDisplay>(StringComparer.OrdinalIgnoreCase);
        var same = true;
        foreach (var (key, display) in Displays)
        {
            if (string.IsNullOrWhiteSpace(key) || display is null)
            {
                same = false;
                continue;
            }
            var kept = display with
            {
                Layout = Enum.GetNames<TilingLayout>().FirstOrDefault(name => name.Equals(display.Layout, StringComparison.OrdinalIgnoreCase))
                    ?? nameof(TilingLayout.Bsp),
                Gap = Math.Clamp(display.Gap, 0, MaxGap)
            };
            same &= clean.TryAdd(key, kept) && kept == display;
        }
        return same ? this : this with { Displays = clean };
    }
}
