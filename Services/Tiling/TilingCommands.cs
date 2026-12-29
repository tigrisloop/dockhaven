namespace Dockhaven.Services.Tiling;

/// <summary>The keyboard commands of tiling: each is one row of the shortcut table.</summary>
internal static class TilingCommands
{
    /// <summary>How far one press moves a shared edge, as a part of the split.</summary>
    private const double Step = 0.05;

    internal static readonly (string Id, string TitleKey)[] All =
    [
        ("pause", "Tiling_Pause"),
        ("focusLeft", "Tiling_FocusLeft"), ("focusRight", "Tiling_FocusRight"), ("focusUp", "Tiling_FocusUp"), ("focusDown", "Tiling_FocusDown"),
        ("swapLeft", "Tiling_SwapLeft"), ("swapRight", "Tiling_SwapRight"), ("swapUp", "Tiling_SwapUp"), ("swapDown", "Tiling_SwapDown"),
        ("resizeLeft", "Tiling_ResizeLeft"), ("resizeRight", "Tiling_ResizeRight"), ("resizeUp", "Tiling_ResizeUp"), ("resizeDown", "Tiling_ResizeDown"),
        ("float", "Tiling_Float"), ("retile", "Tiling_Retile")
    ];

    /// <summary>Runs one command on the window in front (0: none). False when there was nothing to do.</summary>
    internal static bool Run(TilingHost host, string command, nint window)
    {
        switch (command)
        {
            case "pause":
                var paused = !host.Paused;
                host.SetPaused(paused);
                return host.Paused == paused;
            case "float": return host.Float(window);
            case "retile": return host.Retile(window);
        }
        foreach (var direction in Enum.GetValues<TilingDirection>())
        {
            if (command == "focus" + direction) return host.Focus(window, direction);
            if (command == "swap" + direction) return host.Swap(window, direction);
            // The arrow moves an edge of the window: the one on that side outwards, or else the opposite one inwards.
            if (command == "resize" + direction)
                return host.Resize(window, direction, Step) || host.Resize(window, Opposite(direction), -Step);
        }
        return false;
    }

    private static TilingDirection Opposite(TilingDirection direction) => direction switch
    {
        TilingDirection.Left => TilingDirection.Right,
        TilingDirection.Right => TilingDirection.Left,
        TilingDirection.Up => TilingDirection.Down,
        _ => TilingDirection.Up
    };
}
