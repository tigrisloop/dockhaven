using System.Windows;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Glass quality: shown at once like the opacity slider, saved with Apply.</summary>
public partial class SettingsWindow
{
    private void LoadGlassQuality(DockSettings settings) => GlassQualityBox.SelectedIndex = Math.Clamp(settings.GlassQuality, 0, 2);

    private void GlassQuality_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        GlassQuality.Set(Math.Max(0, GlassQualityBox.SelectedIndex));
        PreferenceEdited(sender, e);
    }

    /// <summary>The window closes: whatever was only previewed goes back to what is saved.</summary>
    private void RestoreGlassQuality() => GlassQuality.Set(_preferences.Current.GlassQuality);
}
