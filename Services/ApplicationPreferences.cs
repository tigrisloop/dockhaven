using Dockhaven.Models;

namespace Dockhaven.Services;

public sealed class ApplicationPreferences
{
    private readonly DockSettingsStore _store;
    public DockSettings Current { get; private set; }
    public string? LoadError { get; private set; }
    public event EventHandler? Changed;

    public ApplicationPreferences(DockSettingsStore store)
    {
        _store = store;
        (Current, LoadError) = store.Load();
        ThemeStyles.SetCustom(Current.CustomThemes);
        GenieAnimator.Use(Current);
    }

    public string? Save(DockSettings settings)
    {
        var error = _store.Save(settings);
        if (error is not null) return error;
        Current = settings;
        LoadError = null;
        UiText.Current.SetLanguage(settings.Language);
        // Glass quality depends on the battery saver, so set the saver first or the materials are built with the old power state.
        PowerSaver.Configure(settings.BatterySaver, settings.BatterySaverAuto);
        GlassQuality.Set(settings.GlassQuality);
        GenieAnimator.Use(settings);
        ThemeStyles.SetCustom(settings.CustomThemes);
        ThemeManager.AccentFromWallpaper = settings.AccentFromWallpaper;
        ThemeManager.MusicTint = settings.MusicTint;
        ThemeManager.Apply(AutoTheme.Effective(settings), settings.SurfaceOpacity, settings.Style);
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    /// <summary>The sun moved: show the theme for this moment without saving anything, and let every window know.</summary>
    public void Reapply()
    {
        ThemeManager.AccentFromWallpaper = Current.AccentFromWallpaper;
        ThemeManager.MusicTint = Current.MusicTint;
        ThemeManager.Apply(AutoTheme.Effective(Current), Current.SurfaceOpacity, Current.Style);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
