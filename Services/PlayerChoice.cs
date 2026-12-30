using System.Windows;

namespace Dockhaven.Services;

/// <summary>The players Windows knows, as far as choosing one needs them; tests stand in for it.</summary>
internal interface IMediaPlayers
{
    /// <summary>Asks Windows for the players once; done when they can be listed.</summary>
    Task Ready();
    /// <summary>One id per player that has a session; null when Windows cannot say.</summary>
    IReadOnlyList<string>? Ids();
    /// <summary>Calls <paramref name="changed"/> (on any thread) when a player comes or goes, until disposed.</summary>
    IDisposable Watch(Action changed);
    /// <summary>Does for that player what the media key would do.</summary>
    void Send(string id, uint key);
}

/// <summary>
/// The player picked by hand, or none (Automatic). <see cref="MediaSessions.Choose"/> follows it. Windows has no way to set
/// its own current player, so while one is picked the shared keyboard hook takes the media keys and sends them to it.
/// On Automatic there is no hook and nothing is watched. It goes back to Automatic when the player closes. Not saved.
/// </summary>
internal sealed class PlayerChoice(IMediaPlayers players, InputHooks hooks, Action<Action> post)
{
    internal static PlayerChoice Shared { get; } = new(WindowsPlayers.Shared, InputHooks.Shared,
        action => Application.Current?.Dispatcher.BeginInvoke(action));

    private const uint FirstKey = 0xB0, LastKey = 0xB3; // next, previous, stop, play/pause

    private volatile string? _chosen;
    private volatile int _held; // keys whose press was taken (written on the hook thread only)
    private IDisposable? _keys, _watch;

    internal string? Chosen => _chosen;

    /// <summary>Raised on the UI thread.</summary>
    internal event Action? Changed;

    /// <summary>On the UI thread. Null means Automatic.</summary>
    internal void Choose(string? id)
    {
        if (id is not null && players.Ids() is { } open && !open.Contains(id)) id = null; // it closed while the list was up
        if (id == _chosen) return;
        _chosen = id;
        if (id is not null)
        {
            _watch ??= players.Watch(() => post(Check));
            _keys ??= hooks.Keyboard(OnKey);
        }
        else
        {
            _watch?.Dispose();
            _watch = null;
            Leave();
        }
        Changed?.Invoke();
    }

    private void Check()
    {
        if (_chosen is { } id && players.Ids() is { } open && !open.Contains(id)) Choose(null);
    }

    // The hook stays until the release of a taken press has been taken too.
    private void Leave()
    {
        if (_chosen is not null || _held != 0) return;
        _keys?.Dispose();
        _keys = null;
    }

    // On the hook thread: memory only, the work is queued.
    private bool OnKey(in HookKey key)
    {
        if (key.Vk is < FirstKey or > LastKey) return false;
        var bit = 1 << (int)(key.Vk - FirstKey);
        var taken = (_held & bit) != 0;
        if (!key.Up && _chosen is { } id)
        {
            _held |= bit;
            if (!taken) Send(id, key.Vk); // a held key repeats
            return true;
        }
        _held &= ~bit; // a release, or a press that goes to Windows (and so does its release)
        if (_chosen is null && _held == 0) post(Leave);
        return key.Up && taken;
    }

    // A method of its own, so only a media key makes the closure.
    private void Send(string id, uint vk) => post(() => players.Send(id, vk));
}
