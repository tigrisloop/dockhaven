using System.Windows;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Glass quality and the cat (coat, activity): shown at once like the opacity slider, saved with Apply.</summary>
public partial class SettingsWindow
{
    private void LoadGlassCat(DockSettings settings)
    {
        GlassQualityBox.SelectedIndex = Math.Clamp(settings.GlassQuality, 0, 2);
        CatCoatBox.SelectedIndex = Math.Clamp(settings.CatCoat, 0, 2);
        CatActivityBox.SelectedIndex = Math.Clamp(settings.CatActivity, 0, 2);
    }

    private void GlassCat_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        GlassQuality.Set(Math.Max(0, GlassQualityBox.SelectedIndex));
        CatOptions.Set(Math.Max(0, CatCoatBox.SelectedIndex), Math.Max(0, CatActivityBox.SelectedIndex));
        PreferenceEdited(sender, e);
    }

    /// <summary>The window closes: whatever was only previewed goes back to what is saved.</summary>
    private void RestoreGlassCat()
    {
        GlassQuality.Set(_preferences.Current.GlassQuality);
        CatOptions.Set(_preferences.Current.CatCoat, _preferences.Current.CatActivity);
    }
}
