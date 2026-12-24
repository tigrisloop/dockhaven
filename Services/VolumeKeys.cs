using Dockhaven.Services.Widgets;

namespace Dockhaven.Services;

/// <summary>
/// Takes the volume keys (and the mute key) for the dock: Windows never sees them, so its own volume pop-up stays away,
/// the dock changes the volume by the same 2 % step and shows its own slider card instead.
/// </summary>
internal sealed class VolumeKeys : IDisposable
{
    private const float Step = 0.02f;
    private readonly Func<bool> _enabled;
    private readonly InputHooks _hooks;
    private readonly Action<uint> _change;
    private readonly AudioEndpoint _endpoint = new();
    private readonly object _gate = new();
    private IDisposable? _listening;

    internal VolumeKeys(Func<bool> enabled, bool on = true, InputHooks? hooks = null, Action<uint>? change = null)
    {
        _enabled = enabled;
        _hooks = hooks ?? InputHooks.Shared;
        _change = change ?? Apply;
        Listen(on);
    }

    /// <summary>Off means no hook: the keys are only listened for while the dock is to show them.</summary>
    internal void Listen(bool on)
    {
        if (on == (_listening is not null)) return;
        if (on) _listening = _hooks.Keyboard(OnKey);
        else
        {
            _listening!.Dispose();
            _listening = null;
        }
    }

    // On the hook thread.
    private bool OnKey(in HookKey key)
    {
        if (key.Vk is not (0xAD or 0xAE or 0xAF) || !_enabled()) return false;
        if (key.Message is 0x100 or 0x104) _change(key.Vk);   // key down; the release is swallowed too
        return true;
    }

    // The audio service is asked off the hook (a slow hook makes typing lag), one change at a time.
    private void Apply(uint key) => Task.Run(() =>
    {
        lock (_gate)
        {
            if (key == 0xAD) _endpoint.ToggleMute();
            else _endpoint.Step(key == 0xAF ? Step : -Step);
        }
    });

    public void Dispose()
    {
        Listen(false);
        lock (_gate) _endpoint.Dispose();
    }
}
