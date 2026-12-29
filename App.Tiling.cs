using Dockhaven.Services;
using Dockhaven.Services.Tiling;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>Tiling layouts: a host only once a display is switched on.</summary>
public partial class App
{
    private TilingHost? _tiling;
    private readonly Dictionary<WindowId, Models.TrackedWindow> _tilingApps = [];

    private void StartTiling()
    {
        if (Smoke) return; // the self-test places windows where it likes
        FeaturePreferences.Changed += (_, _) => SyncTiling();
        Placement.RulesChanged += () => _tiling?.RulesChanged();
        SyncTiling();
    }

    private void SyncTiling()
    {
        if (FeaturePreferences.Current.Tiling is { On: true } settings)
        {
            (_tiling ??= TilingHost.ForWindows(TilingFloats)).Configure(settings.Choices());
            return;
        }
        _tiling?.Configure(new Dictionary<string, TilingChoice>()); // puts every window back
        _tilingApps.Clear();
    }

    /// <summary>Whether the window's app has the rule to stay out of tiling.</summary>
    private bool TilingFloats(nint window)
    {
        if (!Prefs.WindowRules.Values.Any(rule => rule.Float) || new NativeWindows().Identify(window) is not { } id) return false;
        if (!_tilingApps.TryGetValue(id, out var app))
        {
            app = Tracker.Snapshot.FirstOrDefault(known => known.Handle == window) ?? NativeWindowTracker.Describe(window);
            if (app is null) return false;
            _tilingApps[id] = app;
        }
        return AppRules.Floats(Prefs.WindowRules, app);
    }

    /// <summary>One of the tiling shortcuts.</summary>
    internal void TilingCommand(string command)
    {
        if (_tiling is null) return;
        var window = WindowCommands.Target(FeatureDock?.WindowBehindKeys ?? 0);
        if (TilingCommands.Run(_tiling, command, window) && command == "pause")
            Ui.ShowHud("IconKeyboard", UiText.Get(_tiling.Paused ? "Tiling_Paused" : "Tiling_Resumed"));
    }
}
