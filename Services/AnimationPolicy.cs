using System.Windows;

namespace Dockhaven.Services;

/// <summary>
/// Whether an endless or decorative animation may run: Windows' own "Animation effects" is on and Dockhaven's switch is on and the battery
/// saver is off (<c>DockSettings.Animate</c> holds all three). Widgets that keep something moving ask here, so none runs when animations are off.
/// </summary>
internal static class AnimationPolicy
{
    /// <summary>Frame rate for slow looping animations (a pulse, a slow turn): a layered window repaints in full on every frame.</summary>
    internal const int LoopFrameRate = 15;

    internal static bool Allowed => SystemParameters.ClientAreaAnimation && (Application.Current is not App app || app.FeaturePreferences.Current.Animate);
}
