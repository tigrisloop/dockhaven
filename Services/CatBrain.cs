namespace Dockhaven.Services;

/// <summary>How lively the dock cat is. One setting: Off is also the still pose used when Windows reduced motion is on.</summary>
internal enum CatActivity { Quiet, Playful, Off }

public enum CatCoat { Ginger, Tuxedo, Silver }

internal enum CatAction { Still, Walk, Sit, Blink, Groom, EarFlick, Stretch, Sleep, Follow, Peek, Hop, Wave, PerkUp, PawTap }

internal enum CatEvent { FirstAppearance, UsbArrival, TransferDone }

/// <summary>What the cat can see this tick: the pointer's place along the dock (null when it is not over the dock).</summary>
internal readonly record struct CatContext(double? Pointer);

/// <summary>
/// The cat's decisions, with no WPF in it so the rules can be tested: what it does next, where it stands and which
/// way it faces. Everything runs on elapsed time (never on the number of ticks): roaming in short bursts that stop
/// near the edge with a 300 ms turn, idle behaviours at least 20 s apart, event reactions at least 60 s apart.
/// </summary>
internal sealed class CatBrain(Random random)
{
    internal const double IdleGap = 20, EventGap = 60, TurnSeconds = 0.3, EdgeStop = 2, PendingLife = 5;
    internal const double WaveSeconds = 1.5, PerkUpSeconds = 1.2, PawTapSeconds = 0.4;

    private double _last = double.NaN, _until, _lastIdleEnd = double.NegativeInfinity, _lastEvent = double.NegativeInfinity;
    private double _turnLeft, _speed = 24, _pendingAt;
    private CatEvent? _pending;
    private CatActivity _activity = CatActivity.Playful;

    internal CatAction Action { get; private set; } = CatAction.Sit;

    /// <summary>Counts every action that starts, so a test can see two of the same kind in a row.</summary>
    internal int Serial { get; private set; }

    internal double ActionStart { get; private set; }

    internal double ActionEnd => _until;

    /// <summary>Distance from the start of the dock; 0 to <see cref="Limit"/>.</summary>
    internal double Position { get; private set; }

    internal double Limit { get; private set; }

    /// <summary>+1 faces the far end of the dock, -1 the near end.</summary>
    internal int Direction { get; private set; } = 1;

    internal bool Turning => _turnLeft > 0;

    internal CatActivity Activity
    {
        get => _activity;
        set
        {
            if (_activity == value) return;
            _activity = value;
            if (value == CatActivity.Off) { Action = CatAction.Still; _pending = null; Serial++; }
            else if (Action == CatAction.Still) Begin(CatAction.Sit, double.IsNaN(_last) ? 0 : _last, 1);
        }
    }

    internal bool Moving => Action is CatAction.Walk or CatAction.Follow or CatAction.Hop && !Turning;

    /// <summary>Puts the cat somewhere on the dock (where it first appears).</summary>
    internal void Place(double position) => Position = Math.Max(0, position);

    internal static bool IsIdleBehaviour(CatAction action) =>
        action is CatAction.Blink or CatAction.Groom or CatAction.EarFlick or CatAction.Stretch or CatAction.Sleep
            or CatAction.Follow or CatAction.Peek or CatAction.Hop;

    /// <summary>How long to wait before the next tick. 0 = nothing to animate, the timer can stop.</summary>
    internal int TickMilliseconds => Action switch
    {
        CatAction.Still => 0,
        CatAction.Sit or CatAction.Sleep when !Turning && _pending is null => 250,
        _ => 50
    };

    /// <summary>Starts an event reaction if the setting allows it and the last one was 60 s ago or more.</summary>
    internal bool Notify(CatEvent kind, double now)
    {
        if (_activity == CatActivity.Off) return false;
        if (_activity == CatActivity.Quiet && kind != CatEvent.FirstAppearance) return false;
        if (now - _lastEvent < EventGap) return false;
        _lastEvent = now;
        _pending = kind;
        _pendingAt = now;
        return true;
    }

    internal void Tick(double now, double limit, CatContext context)
    {
        var dt = double.IsNaN(_last) ? 0 : Math.Clamp(now - _last, 0, 0.25);
        if (double.IsNaN(_last)) { ActionStart = now; _until = now + Rest(); }
        _last = now;
        Limit = Math.Max(0, limit);
        Position = Math.Clamp(Position, 0, Limit);
        if (_activity == CatActivity.Off) { Action = CatAction.Still; return; }
        if (_pending is not null && now - _pendingAt > PendingLife) _pending = null;
        if (_pending is { } kind && !(IsEvent(Action) && now < _until))
        {
            _pending = null;
            if (IsIdleBehaviour(Action)) _lastIdleEnd = now;
            Begin(kind switch
            {
                CatEvent.FirstAppearance => CatAction.Wave,
                CatEvent.UsbArrival => CatAction.PerkUp,
                _ => CatAction.PawTap
            }, now, kind switch { CatEvent.FirstAppearance => WaveSeconds, CatEvent.UsbArrival => PerkUpSeconds, _ => PawTapSeconds });
            return;
        }
        if (_turnLeft > 0) { _turnLeft = Math.Max(0, _turnLeft - dt); return; }
        Move(now, dt, context);
        if (now >= _until) Decide(now, context);
    }

    private static bool IsEvent(CatAction action) => action is CatAction.Wave or CatAction.PerkUp or CatAction.PawTap;

    private void Move(double now, double dt, CatContext context)
    {
        switch (Action)
        {
            case CatAction.Walk:
                Position += Direction * _speed * dt;
                if (Position <= EdgeStop && Direction < 0 || Position >= Limit - EdgeStop && Direction > 0)
                {
                    Position = Math.Clamp(Position, 0, Limit);
                    Direction = -Direction;
                    _turnLeft = TurnSeconds;
                    Begin(CatAction.Sit, now, Rest());
                }
                break;
            case CatAction.Follow:
                if (context.Pointer is not { } target || Math.Abs(target - Position) < 28) { _until = now; break; }
                var wanted = target > Position ? 1 : -1;
                if (wanted != Direction) { Direction = wanted; _turnLeft = TurnSeconds; break; }
                Position = Math.Clamp(Position + Direction * 40 * dt, 0, Limit);
                break;
            case CatAction.Hop:
                Position = Math.Clamp(Position + Direction * 45 * dt, 0, Limit);
                break;
        }
    }

    private void Decide(double now, CatContext context)
    {
        if (IsIdleBehaviour(Action)) _lastIdleEnd = now;
        if (Action is CatAction.Walk or CatAction.Follow or CatAction.Hop)
        {
            Begin(CatAction.Sit, now, Rest());
            return;
        }
        var roll = random.NextDouble();
        var ready = now - _lastIdleEnd >= IdleGap;
        if (ready && _activity == CatActivity.Playful && context.Pointer is { } pointer && roll < 0.4)
        {
            var distance = Math.Abs(pointer - Position);
            var pick = random.NextDouble();
            if (distance > 40 && pick < 0.6) { Begin(CatAction.Follow, now, 4); return; }
            if (distance <= 40 && pick < 0.7) { Begin(CatAction.Peek, now, 1.6); return; }
            Begin(CatAction.Hop, now, 0.6);
            return;
        }
        if (ready && roll < 0.7)
        {
            var pick = random.NextDouble() * 11.5;
            if (pick < 3) Begin(CatAction.Blink, now, 0.35);
            else if (pick < 5) Begin(CatAction.EarFlick, now, 0.6);
            else if (pick < 8) Begin(CatAction.Groom, now, 3.2);
            else if (pick < 10) Begin(CatAction.Stretch, now, 2.2);
            else Begin(CatAction.Sleep, now, 14 + random.NextDouble() * 16);
            return;
        }
        if (Limit < 12) { Begin(CatAction.Sit, now, Rest()); return; }
        var direction = random.Next(2) == 0 ? -1 : 1;
        if (Position <= EdgeStop) direction = 1;
        else if (Position >= Limit - EdgeStop) direction = -1;
        if (direction != Direction) { Direction = direction; _turnLeft = TurnSeconds; }
        _speed = random.NextDouble() < 0.3 ? 46 : 24;
        Begin(CatAction.Walk, now, 2.5 + random.NextDouble() * 3.5);
    }

    private double Rest() => 2 + random.NextDouble() * 4;

    private void Begin(CatAction action, double now, double seconds)
    {
        Action = action;
        ActionStart = now;
        _until = now + seconds;
        Serial++;
    }
}

/// <summary>The three coats: body, light patches (chest, muzzle, paws), dark patches (ear tips, tail tip, nose) and eyes.</summary>
internal static class CatCoats
{
    internal static (System.Windows.Media.Color Body, System.Windows.Media.Color Light, System.Windows.Media.Color Dark, System.Windows.Media.Color Eyes) Colors(CatCoat coat) => coat switch
    {
        CatCoat.Tuxedo => (Rgb(0x3A, 0x3C, 0x47), Rgb(0xF4, 0xF2, 0xEE), Rgb(0x1E, 0x1F, 0x25), Rgb(0xC9, 0xE8, 0x5B)),
        CatCoat.Silver => (Rgb(0xA7, 0xAE, 0xB9), Rgb(0xE6, 0xEA, 0xEF), Rgb(0x5E, 0x65, 0x70), Rgb(0x2D, 0x4A, 0x3B)),
        _ => (Rgb(0xCD, 0x85, 0x3F), Rgb(0xFF, 0xDA, 0xB9), Rgb(0x8B, 0x45, 0x13), Rgb(0x2F, 0x4F, 0x4F))
    };

    private static System.Windows.Media.Color Rgb(byte r, byte g, byte b) => System.Windows.Media.Color.FromRgb(r, g, b);
}
