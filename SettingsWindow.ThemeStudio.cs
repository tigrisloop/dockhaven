using System.Windows;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Opens the Theme Studio from Appearance: the look being shown is the starting point, and the dock follows every edit.</summary>
public partial class SettingsWindow
{
    private ThemeStudioWindow? _studio;

    private void ThemeStudio_Click(object sender, RoutedEventArgs e)
    {
        if (_studio is { } open) { open.Activate(); return; }
        var start = _trying ?? ThemeFile.From(ThemeStyles.Find(SelectedStyle())) ?? ThemeFile.From(ThemeStyles.Find("black"))! with { Name = UiText.Get("StudioNewName") };
        if (start.Name.Length == 0) start = start with { Name = UiText.Get("StudioNewName") };
        _studio = new ThemeStudioWindow(start, TryInStudio, StudioEnded, KeepFromStudio) { Owner = this };
        _studio.Closed += (_, _) => _studio = null;
    }

    private void TryInStudio(ThemeFile file)
    {
        ThemeStyles.SetPreview(file.ToStyle());
        var saved = _preferences.Current;
        _reapplying = true;
        try { ThemeManager.Apply(AutoTheme.Effective(saved), saved.SurfaceOpacity, file.Id); }
        finally { _reapplying = false; }
    }

    private void StudioEnded()
    {
        ThemeStyles.SetPreview(null);
        _reapplying = true;
        try { _preferences.Reapply(); }
        finally { _reapplying = false; }
    }

    private bool KeepFromStudio(ThemeFile file)
    {
        var saved = _preferences.Current;
        var list = (saved.CustomThemes ?? []).Where(theme => theme.Id != file.Id).Append(file).ToArray();
        if (list.Length > ThemeFile.MaxCustomThemes) return false;
        _trying = null;
        ThemeStyles.SetPreview(null);
        ThemePreviewBar.Visibility = Visibility.Collapsed;
        SaveLook(saved with { CustomThemes = list, Style = file.Id }, _applied with { CustomThemes = list, Style = file.Id });
        RebuildStylePicker();
        return true;
    }
}
