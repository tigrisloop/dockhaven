using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Dockhaven.Services;

/// <summary>
/// A video as the desktop wallpaper: a muted, looping video that fills a display and lies right above the
/// desktop window (under every other window, clicks go through it). The video plays in the browser engine that comes
/// with Windows (WebView2): Windows' own WPF video player showed black on PCs with two graphics chips. It pauses while
/// the screen is locked or while the PC runs on battery
/// (or the battery saver is on), or while a fullscreen app is in front. The desktop icons
/// stand under the video, so they are not shown while it plays.
/// Each display can play its own file (from the wallpaper library, remembered by display key) with Fill, Fit or Span, or a
/// playlist rotates through the library. Without a library choice the old single file plays on the main display.
/// A video that cannot be played never replaces one that plays: the last playable background stays.
/// </summary>
internal static class LiveWallpaper
{
    private const string Host = "wallpaper.dockhaven";
    private const int ClickThroughStyles = 0x80000 | 0x20 | 0x80 | 0x08000000;
    internal static bool ClickThroughConfigured => _surfaces.Count > 0 && _surfaces.All(s => s.Handle != 0 &&
        (GetWindowLongPtr(s.Handle, -20).ToInt64() & ClickThroughStyles) == ClickThroughStyles);

    /// <summary>One wallpaper window on one display (or one across all displays for Span).</summary>
    private sealed class Surface
    {
        public string Key = "", Path = "";
        public WallpaperFit Fit;
        public Int32Rect Bounds;
        public Window Window = null!;
        public WebView2 View = null!;
        public nint Handle;
        public bool Ready, Playing, Good, Pending;
    }

    private readonly record struct Want(string Key, string Path, WallpaperFit Fit, Int32Rect Bounds, string? VideoId);

    private static readonly List<Surface> _surfaces = [];
    private static readonly HashSet<string> _failed = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> _slow = new(StringComparer.OrdinalIgnoreCase);
    // Files that failed for a reason that may pass (a share that dropped, a decoder reset): not offered until this time, then tried again.
    private static readonly Dictionary<string, DateTime> _retryAt = new(StringComparer.OrdinalIgnoreCase);
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(2);
    /// <summary>How long an outgoing layout waits for the new one to show a frame before it is closed anyway.</summary>
    internal static readonly TimeSpan OutgoingGrace = TimeSpan.FromSeconds(30);
    private static DateTime _wantedSinceUtc = DateTime.UtcNow;
    private static string _wantedSignature = "";
    private static DispatcherTimer? _watch, _displayDebounce;
    private static bool _locked, _fullScreenPaused, _subscribed, _probing;
    private static DateTime _nextProbeUtc;
    // What the last Reconcile wanted on screen: an outgoing layout stays until every wanted window has shown a frame.
    private static List<Want> _wanted = [];
    private static HashSet<string> _kept = [];
    private static string? _legacyPath;

    private static Surface? Main => _surfaces.FirstOrDefault();
    public static bool Active => _surfaces.Count > 0;

    /// <summary>A video that has drawn a frame lies over the desktop at this point (screen pixels), icons and all.</summary>
    internal static bool Covers(int x, int y) => _surfaces.Any(s => s.Good && IsWindowVisible(s.Handle)
        && x >= s.Bounds.X && x < s.Bounds.X + s.Bounds.Width && y >= s.Bounds.Y && y < s.Bounds.Y + s.Bounds.Height);
    /// <summary>The wallpaper window of the main display and whether its page has loaded (used by the desktop checks).</summary>
    internal static nint Handle => Main?.Handle ?? 0;
    internal static bool Ready => Main?.Ready == true;
    /// <summary>True when a wallpaper window has drawn its first frame (used by the desktop checks).</summary>
    internal static bool FrameShown => _surfaces.Any(s => s.Good);
    internal static bool BrowserStarted => Main?.View.CoreWebView2 is not null;
    public static bool UserPaused { get; private set; }
    /// <summary>Raised when a video turned out to be unplayable or slow, or a display came or went (the settings page refreshes).</summary>
    internal static event Action? StateChanged;

    /// <summary>True when this file failed to play on this PC (it is not tried again until the user picks it again).</summary>
    internal static bool IsFailed(string path) => _failed.Contains(path);
    /// <summary>True when this file dropped more than a few frames per hundred while playing.</summary>
    internal static bool IsSlow(string path) => _slow.Contains(path);
    internal static bool ForgetFailure(string path)
    {
        _slow.Remove(path);
        _retryAt.Remove(path);
        return _failed.Remove(path);
    }

    public static void SetUserPaused(bool paused, string? path)
    {
        UserPaused = paused;
        if (paused) Stop();
        else Apply(true, path);
    }

    private static bool _pauseHooked;

    private static void HookSessionPause()
    {
        if (_pauseHooked) return;
        _pauseHooked = true;
        SessionPause.Changed += OnSessionPauseChanged;
    }

    private static void OnSessionPauseChanged() => Application.Current?.Dispatcher.BeginInvoke(Update);

    public static void SetFullScreenPaused(bool paused)
    {
        if (_fullScreenPaused == paused) return;
        _fullScreenPaused = paused;
        Update();
    }

    private static string? _runtimeVersion;
    private static bool _runtimeChecked;

    /// <summary>The installed WebView2 runtime's version, or null when this PC has none (common on Windows 10 PCs that never ran a current Edge). Read once.</summary>
    internal static string? RuntimeVersion()
    {
        if (_runtimeChecked) return _runtimeVersion;
        try { _runtimeVersion = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or COMException or InvalidOperationException or ArgumentException or DllNotFoundException or BadImageFormatException)
        {
            AppLog.Write("Live wallpaper: no WebView2 runtime found: " + ex.Message);
            _runtimeVersion = null;
        }
        _runtimeChecked = true;
        return string.IsNullOrWhiteSpace(_runtimeVersion) ? null : _runtimeVersion;
    }

    internal static bool RuntimeInstalled => RuntimeVersion() is not null;

    /// <summary>Where Microsoft publishes the small installer for the WebView2 runtime.</summary>
    internal const string RuntimeDownloadUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    /// <summary>The desktop window lies below the video window (so the video is seen, and above the desktop only).</summary>
    public static bool Attached => IsAttached(Handle);

    /// <summary>Every wallpaper window (not only the main display's) lies above the desktop window.</summary>
    private static bool AllAttached() => _surfaces.All(s => s.Handle == 0 || IsAttached(s.Handle));

    private static bool IsAttached(nint handle)
    {
        var desktop = FindWindow("Progman", null);
        if (handle == 0 || desktop == 0 || !IsWindowVisible(handle)) return false;
        var below = GetWindow(handle, 2);
        for (var steps = 0; below != 0 && steps < 50; steps++, below = GetWindow(below, 2))
            if (below == desktop) return true;
        return false;
    }

    /// <summary>Starts, changes or stops the wallpaper to match the settings.</summary>
    private static (bool On, string? Path)? _lastRequest;

    /// <summary>The wallpaper the current virtual desktop has chosen for itself; shown on every display instead of the library's choices.</summary>
    internal static string? Override { get; set; }

    public static void Apply(bool on, string? path)
    {
        using var busy = UiWatchdog.Doing(UiWork.Wallpaper);
        // Picking another video or switching the wallpaper off and on counts as a new request: it resumes playback.
        if (_lastRequest is { } last && last != (on, path)) UserPaused = false;
        _lastRequest = (on, path);
        if (UserPaused || !on) { Stop(); return; }
        _legacyPath = path;
        Subscribe();
        Reconcile();
    }

    /// <summary>Applies the settings again, after the library changed.</summary>
    internal static void Refresh()
    {
        if (_lastRequest is { } request) Apply(request.On, request.Path);
    }

    private static void Subscribe()
    {
        if (_subscribed) return;
        _subscribed = true;
        Microsoft.Win32.SystemEvents.SessionSwitch += SessionSwitch;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplaysChanged;
    }

    /// <summary>
    /// Makes the windows match what the library says each display should play: starts what is missing, changes what
    /// changed, closes what is no longer wanted. A display whose chosen file is missing keeps what it plays now.
    /// </summary>
    private static void Reconcile(Func<string, bool>? exists = null)
    {
        exists ??= Playable;
        var library = WallpaperLibrary.Shared;
        var displays = DisplayIdentity.Connected();
        var keyed = displays.Where(d => d.Key is not null).Select(d => d.Key!).Distinct().ToList();
        // A file that failed to play is not offered again, so a corrupt video never blocks the rest of a playlist.
        var picks = library.Resolve(keyed, exists);
        var wants = new List<Want>();
        var keep = new HashSet<string>();
        (string Path, string? Id)? span = null;
        if (Override is { } forced && exists(forced))
        {
            // This desktop has its own wallpaper: it covers every display, whatever the library says.
            foreach (var display in displays)
                if ((display.Key ?? (display.Primary ? "primary" : null)) is { } forcedKey)
                    wants.Add(new Want(forcedKey, forced, WallpaperFit.Fill, display.Bounds, null));
            displays = [];
        }
        foreach (var display in displays)
        {
            var key = display.Key ?? (display.Primary ? "primary" : null);
            if (key is null) continue;
            if (display.Key is not null && picks.TryGetValue(display.Key, out var pick))
            {
                if (pick.Fit == WallpaperFit.Span) span ??= (pick.Video.Path, pick.Video.Id);
                else wants.Add(new Want(key, pick.Video.Path, pick.Fit, display.Bounds, pick.Video.Id));
            }
            else if (display.Key is not null && library.ChoiceFor(display.Key) is not null)
                keep.Add(key); // chosen, but the file cannot be found: keep what plays now
            else if (display.Primary && !string.IsNullOrWhiteSpace(_legacyPath))
            {
                if (exists(_legacyPath)) wants.Add(new Want(key, _legacyPath, WallpaperFit.Fill, display.Bounds, null));
                else keep.Add(key);
            }
        }
        if (span is { } all && displays.Count > 0)
        {
            wants.Clear();
            keep.Clear();
            wants.Add(new Want("span", all.Path, WallpaperFit.Span, DisplayIdentity.Union(displays), all.Id));
        }

        foreach (var want in wants) Show(want);
        var signature = string.Join("|", wants.Select(w => w.Key + "=" + w.Path));
        if (signature != _wantedSignature) (_wantedSignature, _wantedSinceUtc) = (signature, DateTime.UtcNow);
        (_wanted, _kept) = (wants, keep);
        CloseOutgoing();
        if (_surfaces.Count > 0 || _retryAt.Count > 0) EnsureTimer(); // the timer also brings back a file that is waiting to be retried
        else StopTimer();
        PlaceAll();
        Update();
    }

    /// <summary>True when the file exists and did not fail to play on this PC.</summary>
    private static bool Playable(string path) => WallpaperKinds.SceneId(path) is null && File.Exists(path) && !Blocked(path, DateTime.UtcNow);

    /// <summary>True when the file failed for good, or failed a moment ago for a reason that may pass and is waiting to be tried again.</summary>
    private static bool Blocked(string path, DateTime nowUtc) =>
        _failed.Contains(path) || (_retryAt.TryGetValue(path, out var retry) && retry > nowUtc);

    /// <summary>
    /// Closes the windows of a layout that is no longer wanted, but only once every wanted window has shown a frame:
    /// switching between one video across all displays and one per display never leaves the desktop black, and a
    /// replacement that fails leaves the working layout as it was.
    /// </summary>
    private static void CloseOutgoing()
    {
        var shown = _wanted.All(w => _surfaces.Any(s => s.Key == w.Key && s.Good && !s.Pending))
            || OutgoingGraceOver(_wantedSinceUtc, DateTime.UtcNow);
        foreach (var surface in _surfaces.ToList())
            if (!_wanted.Any(w => w.Key == surface.Key) && !_kept.Contains(surface.Key) && (shown || !surface.Good)) Close(surface);
    }

    /// <summary>True when a new layout has had long enough to show a frame: a window that never does (its browser failed to start, its video never loads) must not keep the old layout on screen for ever.</summary>
    internal static bool OutgoingGraceOver(DateTime wantedSinceUtc, DateTime nowUtc) => nowUtc - wantedSinceUtc >= OutgoingGrace;

    private static void Show(Want want)
    {
        var current = _surfaces.FirstOrDefault(s => s.Key == want.Key && !s.Pending);
        var pending = _surfaces.FirstOrDefault(s => s.Key == want.Key && s.Pending);
        if (pending is not null && SamePath(pending.Path, want.Path)) return; // still loading
        if (current is not null && SamePath(current.Path, want.Path))
        {
            if (pending is not null) Close(pending);
            if (current.Fit != want.Fit)
            {
                current.Fit = want.Fit;
                if (current.View.CoreWebView2 is not null) _ = current.View.CoreWebView2.ExecuteScriptAsync($"v.style.objectFit='{ObjectFit(want.Fit)}'");
            }
            current.Bounds = want.Bounds;
            return;
        }
        if (pending is not null) Close(pending);
        if (Blocked(want.Path, DateTime.UtcNow)) return; // did not play before: not tried again in a loop
        // A background that plays stays until the new one has shown its first frame.
        var replace = current is { Good: true };
        if (!replace && current is not null) Close(current);
        Create(want, pending: replace);
        // "Recently used" is the user's own pick (the settings page marks it); creating a window again after a display change,
        // a failure or a retry must not reorder the list or rewrite the library file.
    }

    private static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string ObjectFit(WallpaperFit fit) => fit == WallpaperFit.Fit ? "contain" : "cover";

    private static void Create(Want want, bool pending)
    {
        HookSessionPause();
        var surface = new Surface { Key = want.Key, Path = want.Path, Fit = want.Fit, Bounds = want.Bounds, Pending = pending };
        surface.View = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.Black, Focusable = false, IsHitTestVisible = false };
        surface.Window = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
            Background = Brushes.Black, Content = surface.View, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = want.Bounds.X, Top = want.Bounds.Y, Width = Math.Max(1, want.Bounds.Width), Height = Math.Max(1, want.Bounds.Height)
        };
        surface.Window.SourceInitialized += (_, _) =>
        {
            surface.Handle = new WindowInteropHelper(surface.Window).Handle;
            EnsureClickThrough(surface);
        };
        surface.Window.DpiChanged += (_, _) => PlaceAll(); // moving onto a display with another scale must not resize the video
        _surfaces.Add(surface);
        surface.Window.Show();
        _ = Load(surface);
    }

    /// <summary>Layered + transparent: mouse clicks go to the desktop under it. Tool window, never active: no taskbar button, no focus. Re-applied when WebView2 has created its child window.</summary>
    private static void EnsureClickThrough(Surface surface)
    {
        if (surface.Handle == 0) return;
        var style = GetWindowLongPtr(surface.Handle, -20).ToInt64();
        if ((style & ClickThroughStyles) == ClickThroughStyles) return;
        SetWindowLongPtr(surface.Handle, -20, new nint(style | ClickThroughStyles));
        SetLayeredWindowAttributes(surface.Handle, 0, 255, 2);
    }

    private static async Task Load(Surface surface)
    {
        var view = surface.View;
        var path = surface.Path;
        try
        {
            var folder = System.IO.Path.Combine(App.DataDirectory, "wallpaper-browser");
            var environment = await CoreWebView2Environment.CreateAsync(null, folder);
            if (!_surfaces.Contains(surface)) return;
            await view.EnsureCoreWebView2Async(environment);
            if (!_surfaces.Contains(surface)) return; // switched off or changed while the browser started
            EnsureClickThrough(surface); // WebView2 creates a native child during initialization
            var core = view.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.WebMessageReceived += (_, e) => Message(surface, e.TryGetWebMessageAsString());
            core.DOMContentLoaded += (_, _) =>
            {
                if (!_surfaces.Contains(surface)) return;
                surface.Ready = true;
                Update();
            };
            // The video's folder is shown to the page under a made-up address (a page may not open files directly).
            var fullPath = System.IO.Path.GetFullPath(path); // a relative path has no folder of its own
            core.SetVirtualHostNameToFolderMapping(Host, System.IO.Path.GetDirectoryName(fullPath)!, CoreWebView2HostResourceAccessKind.Allow);
            var source = $"https://{Host}/{Uri.EscapeDataString(System.IO.Path.GetFileName(fullPath))}";
            if (WallpaperKinds.Of(path) == WallpaperKind.Image)
            {
                // A still picture: the same page with an image where the video would be.
                view.NavigateToString("<!doctype html><meta charset=\"utf-8\"><style>html,body{margin:0;height:100%;background:#000;overflow:hidden;pointer-events:none}"
                    + $"img{{width:100%;height:100%;object-fit:{ObjectFit(surface.Fit)}}}</style>"
                    + $"<img id=\"v\" src=\"{WebUtility.HtmlEncode(source)}\">"
                    + "<script>v.onerror=()=>chrome.webview.postMessage('error 4');v.onload=()=>chrome.webview.postMessage('ok')</script>");
                AppLog.Write("Live wallpaper: started (picture)");
                return;
            }
            view.NavigateToString("<!doctype html><meta charset=\"utf-8\"><style>html,body{margin:0;height:100%;background:#000;overflow:hidden;pointer-events:none}"
                + $"video{{width:100%;height:100%;object-fit:{ObjectFit(surface.Fit)}}}</style>"
                + $"<video id=\"v\" src=\"{WebUtility.HtmlEncode(source)}\" loop muted playsinline disablepictureinpicture></video>"
                + "<script>v.onerror=()=>chrome.webview.postMessage('error '+(v.error?v.error.code:''));"
                + "v.onloadeddata=()=>chrome.webview.postMessage('ok');"
                // After a few hundred frames: how many did this PC drop? (reported once)
                + "const t=setInterval(()=>{if(v.paused||!v.getVideoPlaybackQuality)return;const q=v.getVideoPlaybackQuality();"
                + "if(q.totalVideoFrames>=300){clearInterval(t);chrome.webview.postMessage('quality '+q.droppedVideoFrames+' '+q.totalVideoFrames)}},4000)</script>");
            AppLog.Write("Live wallpaper: started");
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or COMException or InvalidOperationException or IOException)
        {
            AppLog.Write("Live wallpaper: the browser engine could not start: " + ex.Message);
            if (_surfaces.Contains(surface)) Close(surface);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            // WebView2 refuses to map this folder (a path it cannot use): it will not work on a retry either.
            AppLog.Write("Live wallpaper: the video's folder could not be used: " + ex.Message);
            if (_surfaces.Contains(surface)) Failed(surface);
        }
    }

    private static void Message(Surface surface, string? text)
    {
        if (!_surfaces.Contains(surface) || text is null) return;
        if (text == "ok")
        {
            surface.Good = true;
            if (surface.Pending)
            {
                surface.Pending = false;
                foreach (var old in _surfaces.Where(s => s.Key == surface.Key && s != surface).ToList()) Close(old);
                PlaceAll();
            }
            CloseOutgoing(); // the replacement layout has a frame now: the old one can go
            return;
        }
        if (text.StartsWith("quality ", StringComparison.Ordinal))
        {
            var numbers = text[8..].Split(' ');
            if (numbers.Length == 2 && int.TryParse(numbers[0], out var dropped) && int.TryParse(numbers[1], out var total)
                && WallpaperProbe.DropsTooMany(dropped, total) && _slow.Add(surface.Path))
            {
                AppLog.Write($"Live wallpaper: this PC dropped {dropped} of {total} frames");
                StateChanged?.Invoke();
            }
            return;
        }
        AppLog.Write("Live wallpaper: the video could not be played (" + text + ")");
        Failed(surface, permanent: IsPermanentError(text));
    }

    /// <summary>
    /// "error 3" (cannot decode) and "error 4" (format not supported) will fail again; "error 1" (stopped) and "error 2" (network,
    /// e.g. a share that dropped for a moment) may pass, so those files are tried again later instead of being given up on.
    /// </summary>
    internal static bool IsPermanentError(string message)
    {
        var code = message.StartsWith("error", StringComparison.Ordinal) ? message[5..].Trim() : "";
        return !(code is "1" or "2");
    }

    private static void Failed(Surface surface, bool permanent = true)
    {
        if (permanent) _failed.Add(surface.Path);
        else _retryAt[surface.Path] = DateTime.UtcNow + RetryDelay;
        Close(surface); // a pending one leaves the old background in place
        StateChanged?.Invoke();
        // Resolve the next candidate (the failed file is no longer offered): a playlist keeps rotating past a corrupt video.
        // Every failure adds a file to the failed set or the retry list, so this ends when all of them have failed.
        Application.Current?.Dispatcher.BeginInvoke(() => { if (_subscribed && !UserPaused) Reconcile(); });
    }

    private static void Close(Surface surface)
    {
        _surfaces.Remove(surface);
        if (_surfaces.Count == 0) StopTimer();
        var window = surface.Window;
        var view = surface.View;
        surface.Handle = 0;
        surface.Ready = false;
        try { window.Close(); } catch (InvalidOperationException) { }
        view.Dispose();
    }

    public static void Stop()
    {
        StopTimer();
        _displayDebounce?.Stop();
        _displayDebounce = null;
        if (_subscribed)
        {
            _subscribed = false;
            Microsoft.Win32.SystemEvents.SessionSwitch -= SessionSwitch;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplaysChanged;
        }
        foreach (var surface in _surfaces.ToList()) Close(surface);
        // Off, the wallpaper listens to nothing: the handler is put back by the next Create.
        if (_pauseHooked)
        {
            _pauseHooked = false;
            SessionPause.Changed -= OnSessionPauseChanged;
        }
    }

    private static void EnsureTimer()
    {
        if (_watch is not null) return;
        _watch = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _watch.Tick += (_, _) => Tick();
        _watch.Start();
    }

    private static void StopTimer()
    {
        _watch?.Stop();
        _watch = null;
    }

    private static void Tick()
    {
        // A playlist moves on when its interval has passed (never while it has one video to show). The deadline is checked
        // first and costs nothing; only then are the files looked at, and that happens off the UI thread: a disconnected
        // network share must never freeze the desktop.
        var library = WallpaperLibrary.Shared;
        var now = DateTime.UtcNow;
        if (_retryAt.Count > 0 && _retryAt.Values.Min() <= now)
        {
            foreach (var path in _retryAt.Where(r => r.Value <= now).Select(r => r.Key).ToList()) _retryAt.Remove(path);
            Reconcile(); // a file that failed for a passing reason is tried again
            return;
        }
        CloseOutgoing(); // an outgoing layout whose replacement never shows a frame leaves after the grace time
        if (!_probing && now >= _nextProbeUtc && library.RotationDeadlinePassed(now))
        {
            _probing = true;
            _ = RotateAfterProbe(library, library.PlaylistPaths());
            return;
        }
        Update();
    }

    private static async Task RotateAfterProbe(WallpaperLibrary library, IReadOnlyList<string> paths)
    {
        Dictionary<string, bool> probed;
        try { probed = await Task.Run(() => paths.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(p => p, File.Exists, StringComparer.OrdinalIgnoreCase)); }
        finally { _probing = false; }
        // Back on the UI thread. A single-video playlist is looked at again only every half minute.
        _nextProbeUtc = DateTime.UtcNow.AddSeconds(30);
        if (!_subscribed || _surfaces.Count == 0 || !ReferenceEquals(library, WallpaperLibrary.Shared)) return;
        bool Exists(string path) => (probed.TryGetValue(path, out var found) ? found : File.Exists(path)) && !Blocked(path, DateTime.UtcNow);
        if (library.RotationDue(DateTime.UtcNow, Exists))
        {
            _nextProbeUtc = DateTime.MinValue;
            library.AdvancePlaylist(DateTime.UtcNow, Exists);
            library.Save();
            Reconcile(Exists);
        }
    }

    private static void SessionSwitch(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        _locked = e.Reason is Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect;
        Application.Current?.Dispatcher.BeginInvoke(Update);
    }

    /// <summary>A display came or went: after a short pause the windows are matched to the displays again.</summary>
    private static void DisplaysChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        _displayDebounce ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _displayDebounce.Tick -= DisplaysSettled;
        _displayDebounce.Tick += DisplaysSettled;
        _displayDebounce.Stop();
        _displayDebounce.Start();
    });

    private static void DisplaysSettled(object? sender, EventArgs e)
    {
        _displayDebounce?.Stop();
        if (!_subscribed) return;
        Reconcile();
        StateChanged?.Invoke();
    }

    /// <summary>Every video at the very bottom of its display, the desktop window directly under them.</summary>
    private static void PlaceAll()
    {
        foreach (var surface in _surfaces)
        {
            if (surface.Handle == 0) continue;
            EnsureClickThrough(surface);
            var b = surface.Bounds;
            SetWindowPos(surface.Handle, 1, b.X, b.Y, b.Width, b.Height, 0x0010 | 0x0040); // HWND_BOTTOM, no activate, show
            if (FindWindow("Progman", null) is var desktop and not 0)
                SetWindowPos(desktop, surface.Handle, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // size and place kept, no activate
        }
    }

    /// <summary>Plays only while the wallpaper can be seen, and keeps the desktop window under the video.</summary>
    private static void Update()
    {
        using var busy = UiWatchdog.Doing(UiWork.Wallpaper);
        if (_surfaces.Count == 0) return;
        if (!AllAttached()) PlaceAll(); // clicking the desktop or Explorer restarting can lift the desktop window above it
        else foreach (var surface in _surfaces) EnsureClickThrough(surface);
        var play = !PowerSaver.Active && !PowerSaver.OnBattery && !_locked && !_fullScreenPaused && !SessionPause.Paused;
        foreach (var surface in _surfaces.ToList())
        {
            if (!surface.Ready || surface.View.CoreWebView2 is null || play == surface.Playing) continue;
            surface.Playing = play;
            AppLog.Write($"Live wallpaper: {(play ? "playing" : "paused")} (battery saver {PowerSaver.Active}, on battery {PowerSaver.OnBattery}, locked {_locked}, fullscreen {_fullScreenPaused})");
            _ = surface.View.CoreWebView2.ExecuteScriptAsync(play ? "if(v.play)v.play()" : "if(v.pause)v.pause()");
            _ = SuspendAsync(surface, !play);
        }
    }

    /// <summary>While paused (locked, full screen, battery saver) the page is suspended and asked to use little memory; playing again resumes it.</summary>
    private static async Task SuspendAsync(Surface surface, bool suspend)
    {
        try
        {
            var core = surface.View.CoreWebView2;
            if (core is null) return;
            core.MemoryUsageTargetLevel = suspend ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
            if (suspend)
            {
                surface.View.Visibility = Visibility.Hidden; // WebView2 only suspends a page that is not shown
                if (!surface.Playing && _surfaces.Contains(surface)) await core.TrySuspendAsync();
                // The PC may have been unlocked while that ran (Resume does nothing until the suspend has finished): bring it back now.
                if (surface.Playing && _surfaces.Contains(surface)) Wake(surface, core);
            }
            else Wake(surface, core);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
        {
            AppLog.Write("Live wallpaper suspend: " + ex.Message);
        }
    }

    private static void Wake(Surface surface, CoreWebView2 core)
    {
        if (core.IsSuspended) core.Resume();
        core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
        surface.View.Visibility = Visibility.Visible;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string cls, string? title);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
