using System.IO;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Import and export looks as small theme files: a new look is tried first and only kept when the user says so.</summary>
public partial class SettingsWindow
{
    private ThemeFile? _trying;
    private Func<DockSettings, DockSettings>? _keeping;   // what Keep saves for the theme being tried
    private bool _reapplying;

    /// <summary>Lets a tap on any look change the dock at once (the look is judged on the real dock).</summary>
    private void HookStyleChoices()
    {
        foreach (var choice in StylePicker.Children.OfType<RadioButton>())
            choice.Checked += (_, _) =>
            {
                EndTrying();
                SaveLook(_preferences.Current with { Style = (string)choice.Tag }, _applied with { Style = (string)choice.Tag });
                UpdateThemeButtons();
            };
    }

    private void RebuildStylePicker()
    {
        var wasInitializing = _initializing;
        _initializing = true;
        try
        {
            StylePicker.Children.Clear();
            BuildStylePicker();
            var style = ThemeStyles.Find(_preferences.Current.Style).Id;
            foreach (var choice in StylePicker.Children.OfType<RadioButton>()) choice.IsChecked = (string)choice.Tag == style;
        }
        finally { _initializing = wasInitializing; }
        HookStyleChoices();
        UpdateThemeButtons();
    }

    private void UpdateThemeButtons() =>
        ThemeRemoveButton.Visibility = SelectedStyle().StartsWith(ThemeFile.IdPrefix, StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;

    private void ThemeImport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = $"{UiText.Get("ThemeFileFilter")} (*{ThemeFile.FileExtension};*.json)|*{ThemeFile.FileExtension};*.json",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        var (file, problem) = ThemeFile.Read(dialog.FileName);
        if (file is null) { ShowResult(problem!.Message, error: true); return; }
        TryTheme(file);
    }

    private static DockSettings Added(DockSettings saved, ThemeFile file) =>
        saved with { CustomThemes = (saved.CustomThemes ?? []).Where(theme => theme.Id != file.Id).Append(file).ToArray() };

    /// <summary>Shows a look on the dock with Keep and Undo. False when there is no room for it. <paramref name="keeping"/> is what
    /// Keep saves, when that is more than adding it (the gallery also writes down what it installed, and replaces on an update).</summary>
    private bool TryTheme(ThemeFile file, Func<DockSettings, DockSettings>? keeping = null)
    {
        keeping ??= saved => Added(saved, file);
        if (keeping(_preferences.Current).CustomThemes!.Count > ThemeFile.MaxCustomThemes)
        {
            ShowResult(UiText.Get("ThemeTooMany"), error: true);
            return false;
        }
        EndTrying();
        _trying = file;
        _keeping = keeping;
        ThemeStyles.SetPreview(file.ToStyle());
        var saved = _preferences.Current;
        ThemeManager.Apply(AutoTheme.Effective(saved), saved.SurfaceOpacity, file.Id);
        ThemePreviewText.Text = UiText.Format("ThemePreviewBar", file.Name);
        ThemePreviewBar.Visibility = Visibility.Visible;
        SaveStatus.Visibility = Visibility.Collapsed;
        ThemeKeepButton.Focus();
        return true;
    }

    private void ThemeKeep_Click(object sender, RoutedEventArgs e)
    {
        if (_trying is not { } file || _keeping is not { } keeping) return;
        var next = keeping(_preferences.Current);
        var list = next.CustomThemes!;
        if (list.Count > ThemeFile.MaxCustomThemes) { ShowResult(UiText.Get("ThemeTooMany"), error: true); return; }
        _trying = null;
        ThemeStyles.SetPreview(null);
        ThemePreviewBar.Visibility = Visibility.Collapsed;
        SaveLook(next with { Style = file.Id }, _applied with { CustomThemes = list, Style = file.Id });
        RebuildStylePicker();
    }

    private void ThemeUndo_Click(object sender, RoutedEventArgs e) => EndTrying();

    /// <summary>Drops the look being tried and shows the saved one again (nothing was written).</summary>
    private void EndTrying()
    {
        if (_trying is null) return;
        _trying = null;
        ThemeStyles.SetPreview(null);
        ThemePreviewBar.Visibility = Visibility.Collapsed;
        // Showing the saved look again is not a change made elsewhere: do not reload the controls (that would undo a click in progress).
        _reapplying = true;
        try { _preferences.Reapply(); }
        finally { _reapplying = false; }
    }

    private void ThemeExport_Click(object sender, RoutedEventArgs e)
    {
        var file = _trying ?? ThemeFile.From(ThemeStyles.Find(SelectedStyle()));
        if (file is null) { ShowResult(UiText.Get("ThemeExportGlass"), error: false); return; }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = $"{UiText.Get("ThemeFileFilter")} (*{ThemeFile.FileExtension})|*{ThemeFile.FileExtension}",
            FileName = string.Concat(file.Name.Where(c => !Path.GetInvalidFileNameChars().Contains(c))) + ThemeFile.FileExtension,
            DefaultExt = ThemeFile.FileExtension,
            AddExtension = true
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, file.ToJson(), new System.Text.UTF8Encoding(false));
            ShowResult(UiText.Format("ThemeExported", Path.GetFileName(dialog.FileName)), error: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowResult(UiText.Get("ThemeSaveFailed"), error: true);
        }
    }

    private void ThemeRemove_Click(object sender, RoutedEventArgs e)
    {
        var id = SelectedStyle();
        var saved = _preferences.Current;
        if (saved.CustomThemes is not { } themes || themes.All(theme => theme.Id != id)) return;
        var list = themes.Where(theme => theme.Id != id).ToArray();
        SaveLook(saved with { CustomThemes = list, Style = ThemeStyles.Glass, ThemeGallery = saved.ThemeGallery?.Without(id) }, _applied with { CustomThemes = list, Style = ThemeStyles.Glass });
        RebuildStylePicker();
    }
}
