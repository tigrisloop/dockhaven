using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Dockhaven.Services;

/// <summary>
/// A PC without a real graphics card (or with an old one), with little memory or with one or two processor cores. The dock looks and works
/// the same there; it only draws its animations at 30 pictures a second, shows the wallpaper in its glass instead of the windows behind it,
/// and reads the app screen's icons when it opens instead of beforehand.
/// </summary>
internal static class WeakPc
{
    private static readonly Lazy<bool> Is = new(() => IsWeak(RenderCapability.Tier >> 16, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, Environment.ProcessorCount));

    /// <summary>Ask on the UI thread the first time (it asks WPF about the graphics card).</summary>
    internal static bool Active => Is.Value;

    internal static bool IsWeak(int renderTier, long memoryBytes, int cores) => renderTier < 2 || memoryBytes < 5L << 30 || cores <= 2;

    /// <summary>Call once at start, before the first animation. An animation that asks for its own rate keeps it.</summary>
    internal static void LimitFrameRate()
    {
        if (Active) Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline), new FrameworkPropertyMetadata(30));
    }
}
