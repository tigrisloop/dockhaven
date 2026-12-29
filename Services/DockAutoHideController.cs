using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dockhaven.Models;

namespace Dockhaven.Services;

public sealed class DockAutoHideController : IDisposable
{
    private readonly Window _window;
    private readonly nint _windowHandle;
    private readonly TranslateTransform _dockTranslate;
    private readonly FrameworkElement _dockSurface;
    private readonly Func<bool> _isInteractionLocked;
    private readonly DispatcherTimer _hideTimer;
    // The pointer has to rest on the bottom edge briefly; brushing past it does nothing.
    private readonly DispatcherTimer _revealTimer;
    private bool _disposed;
    private readonly List<IDisposable> _listeners = [];
    private nint _tested; // the window that gave the last answer
    private bool _checkQueued;
    private bool _followForGlass;

    public AutoHideMode Mode { get; private set; } = AutoHideMode.Disabled;
    public bool IsHidden { get; private set; }
    public bool IsMouseOverDock { get; private set; }
    public bool IsMouseAtEdge { get; private set; }
    public bool HasOverlap { get; private set; }

    public event Action<bool>? VisibilityChanged;

    // What it asks of Windows; tests put their own in.
    internal WindowEvents Events { get; init; } = WindowEvents.Shared;
    internal Func<(bool Behind, nint Window)> Look { get; set; }
    internal Func<nint> Foreground { get; init; } = GetForegroundWindow;
    internal Func<bool> Asleep { get; set; }

    public DockAutoHideController(
        Window window,
        nint windowHandle,
        TranslateTransform dockTranslate,
        FrameworkElement dockSurface,
        Func<bool> isInteractionLocked)
    {
        _window = window;
        _windowHandle = windowHandle;
        _dockTranslate = dockTranslate;
        _dockSurface = dockSurface;
        _isInteractionLocked = isInteractionLocked;
        Look = () => DockOverlap.Look(_windowHandle);
        Asleep = () => !_window.IsVisible || SessionPause.Paused;

        _hideTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            // Leaving the dock hides it almost at once; a short grace keeps a wobbly pointer from flickering it.
            Interval = TimeSpan.FromMilliseconds(90)
        };
        _hideTimer.Tick += HideTimer_Tick;
        _revealTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(160)
        };
        _revealTimer.Tick += (_, _) =>
        {
            _revealTimer.Stop();
            if (IsMouseAtEdge && IsHidden) AnimateReveal();
        };
    }

    private bool _stepAside;

    /// <summary>
    /// The app in front has a rule "hide the dock while this app is in front": the dock steps aside (and comes back at the
    /// edge or when the app is no longer in front) even when auto-hide is off.
    /// </summary>
    public bool StepAside
    {
        get => _stepAside;
        set
        {
            if (_stepAside == value) return;
            _stepAside = value;
            if (_stepAside || Mode != AutoHideMode.Disabled) EvaluateState();
            else if (IsHidden) AnimateReveal();
        }
    }

    public void SetMode(AutoHideMode mode)
    {
        if (Mode == mode) return;
        Mode = mode;
        Listen();
        if (Mode == AutoHideMode.Smart) QueueCheck(); // queued: at the start the dock is not in its place yet
        if (Mode == AutoHideMode.Disabled && !_stepAside)
        {
            _hideTimer.Stop();
            AnimateReveal();
        }
        else
        {
            EvaluateState();
        }
    }

    public void OnMouseEnterDock()
    {
        IsMouseOverDock = true;
        _hideTimer.Stop();
        if (IsHidden)
        {
            AnimateReveal();
        }
    }

    public void OnMouseLeaveDock()
    {
        IsMouseOverDock = false;
        EvaluateState();
    }

    public void OnMouseEnterEdge()
    {
        IsMouseAtEdge = true;
        _hideTimer.Stop();
        if (IsHidden)
        {
            // Reveal immediately when the pointer reaches the bottom edge.
            _revealTimer.Stop();
            AnimateReveal();
        }
    }

    public void OnMouseLeaveEdge()
    {
        IsMouseAtEdge = false;
        _revealTimer.Stop();
        EvaluateState();
    }

    /// <summary>A window on the dock's display reaches behind the dock (the dock's glass then turns plain grey).</summary>
    public bool WindowBehind { get; private set; }

    public event Action? WindowBehindChanged;

    /// <summary>The dock's glass wants to know what is behind it, also when smart auto-hide is off.</summary>
    internal bool FollowForGlass
    {
        set
        {
            if (_followForGlass == value) return;
            _followForGlass = value;
            Listen();
            if (value) QueueCheck(); // queued: the caller is drawing the glass now
        }
    }

    /// <summary>Looks what is behind the dock now; called when another window comes to the front.</summary>
    public void CheckWindows()
    {
        // The dock also calls this at every change of the window in front: nothing is walked when nobody uses the answer.
        if (_disposed || Mode != AutoHideMode.Smart && !_followForGlass || Asleep()) return;
        var (behind, tested) = Look();
        _tested = tested;
        if (behind != WindowBehind)
        {
            WindowBehind = behind;
            WindowBehindChanged?.Invoke();
        }
        if (Mode != AutoHideMode.Smart) return;
        HasOverlap = behind;
        EvaluateState();
    }

    // The window on top moving, closing or minimizing changes the answer without another window coming to the front. These are the
    // ranges the window tracker listens to anyway (only the cloak is one more), and only while the answer is used.
    private void Listen()
    {
        var wanted = !_disposed && (Mode == AutoHideMode.Smart || _followForGlass);
        if (wanted == (_listeners.Count > 0)) return;
        if (!wanted)
        {
            foreach (var listener in _listeners) listener.Dispose();
            _listeners.Clear();
            return;
        }
        foreach (var (first, last) in new[]
        {
            (WindowEvents.Create, WindowEvents.Hide), (WindowEvents.StateChange, WindowEvents.LocationChange),
            (WindowEvents.MinimizeStart, WindowEvents.MinimizeEnd), (WindowEvents.Cloaked, WindowEvents.Cloaked)
        })
        {
            if (Events.Listen(first, last, OnWindowEvent) is { } listener) _listeners.Add(listener);
        }
    }

    private void OnWindowEvent(WindowEvent e)
    {
        if (DockOverlap.Concerns(e, _tested, Foreground())) QueueCheck();
    }

    /// <summary>
    /// A move or a close sends many events: one look answers them all. Nothing is looked at while the dock is hidden or the session is
    /// locked; that is asked when the look is made, after a dock that a full-screen app had hidden is back.
    /// </summary>
    private void QueueCheck()
    {
        if (_checkQueued) return;
        _checkQueued = true;
        _window.Dispatcher.BeginInvoke(() =>
        {
            _checkQueued = false;
            CheckWindows();
        }, DispatcherPriority.Background);
    }

    public void EvaluateState()
    {
        if (_disposed || (Mode == AutoHideMode.Disabled && !_stepAside)) return;

        if (ShouldHide())
        {
            if (!IsHidden && !_hideTimer.IsEnabled)
            {
                _hideTimer.Start();
            }
        }
        else
        {
            _hideTimer.Stop();
            if (IsHidden)
            {
                AnimateReveal();
            }
        }
    }

    private bool ShouldHide()
    {
        if (Mode == AutoHideMode.Disabled && !_stepAside) return false;
        if (IsMouseOverDock || IsMouseAtEdge) return false;
        if (_isInteractionLocked()) return false;
        if (_stepAside || Mode == AutoHideMode.Always) return true;
        if (Mode == AutoHideMode.Smart) return HasOverlap;
        return false;
    }

    private void HideTimer_Tick(object? sender, EventArgs e)
    {
        _hideTimer.Stop();
        if (ShouldHide() && !IsHidden)
        {
            AnimateHide();
        }
    }

    public void AnimateReveal()
    {
        IsHidden = false;
        _hideTimer.Stop();
        var anim = new DoubleAnimation
        {
            To = 0,
            Duration = TimeSpan.FromMilliseconds(150),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        _dockTranslate.BeginAnimation(TranslateTransform.YProperty, anim);
        VisibilityChanged?.Invoke(true);
    }

    public void AnimateHide()
    {
        IsHidden = true;
        double hideOffset = Math.Max(72, _dockSurface.ActualHeight + 16);
        var anim = new DoubleAnimation
        {
            To = hideOffset,
            Duration = TimeSpan.FromMilliseconds(150),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        _dockTranslate.BeginAnimation(TranslateTransform.YProperty, anim);
        VisibilityChanged?.Invoke(false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Listen();
        _hideTimer.Stop();
        _hideTimer.Tick -= HideTimer_Tick;
        _revealTimer.Stop();
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
}
