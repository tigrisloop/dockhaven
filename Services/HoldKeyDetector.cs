namespace Dockhaven.Services;

internal enum HoldStep : byte
{
    None,
    /// <summary>A hold began: ask <see cref="HoldKeyDetector.Elapsed"/> at <see cref="HoldKeyDetector.Due"/>.</summary>
    Wait,
    /// <summary>Another key was pressed while the hold was showing something.</summary>
    Interrupted,
    /// <summary>The key that had been held long enough was released: that release is not a tap.</summary>
    LetGo
}

/// <summary>
/// Tells a key held alone for <paramref name="delay"/> ms from a tap or a shortcut. A pure state machine: it is fed every press
/// and release and a clock, and reads and sends nothing itself. A release can get lost (a lock, a Windows prompt, remote
/// desktop), so a press of a key that was not down always starts over.
/// </summary>
internal sealed class HoldKeyDetector(uint[] keys, long delay)
{
    private enum State : byte { Idle, Waiting, Shown, Interrupted }

    private State _state;
    private uint _key;

    /// <summary>The hold in progress is showing something.</summary>
    internal bool Shown => _state == State.Shown;

    /// <summary>The last hold ran long enough to show. Stays set after its release, until the next hold begins.</summary>
    internal bool Took { get; private set; }

    /// <summary>When the hold in progress has lasted long enough.</summary>
    internal long Due { get; private set; }

    /// <summary>The key of the hold in progress, or of the last one.</summary>
    internal uint Key => _key;

    /// <param name="wasDown">The key was already down: a repeat.</param>
    /// <param name="otherModifier">Shift, Ctrl, Alt or a Windows key other than this one is held.</param>
    internal HoldStep Down(uint vk, long now, bool wasDown, bool otherModifier)
    {
        if (Array.IndexOf(keys, vk) < 0) return Spoil();
        if (wasDown) return HoldStep.None;
        if (otherModifier) return Spoil();
        (_state, _key, Due, Took) = (State.Waiting, vk, now + delay, false);
        return HoldStep.Wait;
    }

    private HoldStep Spoil()
    {
        if (_state == State.Waiting) _state = State.Idle;
        if (_state != State.Shown) return HoldStep.None;
        _state = State.Interrupted;
        return HoldStep.Interrupted;
    }

    internal HoldStep Up(uint vk)
    {
        if (_state == State.Idle || vk != _key) return HoldStep.None;
        var shown = _state != State.Waiting;
        _state = State.Idle;
        return shown ? HoldStep.LetGo : HoldStep.None;
    }

    /// <summary>True once, when the hold has lasted long enough and nothing speaks against showing.</summary>
    internal bool Elapsed(long now, bool stillDown, bool blocked)
    {
        if (_state != State.Waiting) return false;
        if (!stillDown || blocked)
        {
            _state = State.Idle;
            return false;
        }
        if (now < Due) return false;
        (_state, Took) = (State.Shown, true);
        return true;
    }
}
