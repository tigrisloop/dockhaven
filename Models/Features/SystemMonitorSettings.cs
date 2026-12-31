namespace Dockhaven.Models;

/// <summary>Settings of "System monitor and alerts". A missing record means the feature is off.</summary>
public sealed record SystemMonitorSettings
{
    /// <summary>A small processor graph in the island.</summary>
    public bool IslandGraph { get; init; }
    /// <summary>Alert levels, 0 = off: percent, and °C for the graphics card.</summary>
    public int CpuAlert { get; init; }
    public int MemoryAlert { get; init; }
    public int GpuAlert { get; init; }
    public int TemperatureAlert { get; init; }

    /// <summary>Settings from a file are untrusted: put every value back into its allowed range here.</summary>
    public SystemMonitorSettings Clean() => this with
    {
        CpuAlert = Level(CpuAlert, 100), MemoryAlert = Level(MemoryAlert, 100), GpuAlert = Level(GpuAlert, 100),
        TemperatureAlert = Level(TemperatureAlert, 110)
    };

    private static int Level(int saved, int most) => saved <= 0 ? 0 : Math.Clamp(saved, 50, most);
}
