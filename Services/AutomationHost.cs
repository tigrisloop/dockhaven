using System.Diagnostics;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services.Widgets;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>Everything the host asks of Windows and the dock, so a test can stand in for all of it.</summary>
internal interface IAutomationPlatform : IAutomationEffects
{
    DateTime Now { get; }
    bool Locked { get; }
    bool FullScreen { get; }
    AutomationsSettings? Settings { get; }
    AutomationReadings Read(IReadOnlyList<AutomationRule> rules, AutomationSource sources, DateTime now);
    IDisposable Watch(AutomationSource source, Action<UsbArrival?> signal);
    IDisposable After(TimeSpan wait, Action then);
    void UsbNeedChanged();
}

/// <summary>
/// Runs the automations. A watcher or timer exists only while a rule that is switched on uses it. While the PC is locked or the
/// display is off the clock is stopped; a full-screen app holds back what the clock looks at. A time that passes then is skipped.
/// </summary>
internal sealed class AutomationHost : IDisposable
{
    private const AutomationSource Timed = AutomationSource.Clock | AutomationSource.Prayer;
    private static readonly TimeSpan DisplaySettle = TimeSpan.FromSeconds(2);
    private readonly IAutomationPlatform _platform;
    private readonly AutomationEngine _engine = new();
    private readonly Dictionary<AutomationSource, IDisposable> _watches = [];
    private IReadOnlyList<AutomationRule> _rules = [];
    private IDisposable? _afterWake, _afterDisplay;
    private bool _usb, _disposed;

    public AutomationHost(IAutomationPlatform platform)
    {
        _platform = platform;
        Sync();
    }

    internal AutomationLog Log { get; } = new();

    /// <summary>The settings changed.</summary>
    internal void Sync()
    {
        if (_disposed) return;
        var rules = Automations.Active(_platform.Settings);
        var changed = !rules.SequenceEqual(_rules);
        _rules = rules;
        SyncWatches();
        var usb = Automations.Needs(rules).HasFlag(AutomationSource.Usb);
        if (usb != _usb)
        {
            _usb = usb;
            _platform.UsbNeedChanged();
        }
        if (changed) Evaluate(Automations.Needs(rules)); // a new rule learns what is there now; it does not fire for it
    }

    private void SyncWatches()
    {
        var need = Automations.Needs(_rules);
        if (_platform.Locked) need &= ~Timed;
        foreach (var source in Enum.GetValues<AutomationSource>())
        {
            if (source == AutomationSource.None) continue;
            if (!need.HasFlag(source)) { if (_watches.Remove(source, out var watch)) watch.Dispose(); }
            else if (!_watches.ContainsKey(source)) _watches[source] = _platform.Watch(source, usb => Signal(source, usb));
        }
    }

    private void Signal(AutomationSource source, UsbArrival? usb)
    {
        if (_disposed) return;
        switch (source)
        {
            case AutomationSource.Resume:
                _engine.Resumed(_platform.Now);
                LookAgain();
                break;
            case AutomationSource.Session:
                SyncWatches();
                if (_platform.Locked) break;
                _engine.Settle(_platform.Now); // the network and the displays may still be coming back
                Evaluate(Automations.Needs(_rules));
                LookAgain();
                break;
            case AutomationSource.Usb:
                if (usb is { } arrival && !_platform.Locked) Execute(_engine.Arrived(_rules, arrival, _platform.Now));
                break;
            case AutomationSource.Display: // screens come and go while Windows changes the layout: look once it has settled
                _afterDisplay?.Dispose();
                _afterDisplay = _platform.After(DisplaySettle, () => Evaluate(AutomationSource.Display));
                break;
            case AutomationSource.Clock or AutomationSource.Prayer:
                Evaluate(Timed);
                break;
            default:
                Evaluate(source);
                break;
        }
    }

    /// <summary>Once the minute of grace is over, what is still gone counts as gone.</summary>
    private void LookAgain()
    {
        _afterWake?.Dispose();
        _afterWake = _platform.After(AutomationEngine.Grace + TimeSpan.FromSeconds(1), () => Evaluate(Automations.Needs(_rules)));
    }

    private void Evaluate(AutomationSource sources)
    {
        if (_disposed || _platform.Locked) return;
        sources &= Automations.Needs(_rules);
        if (_platform.FullScreen) sources &= ~Timed;
        var now = _platform.Now;
        Execute(_engine.Step(_rules, _platform.Read(_rules, sources, now)));
    }

    private void Execute(IReadOnlyList<AutomationFire> fires)
    {
        foreach (var (rule, loop) in fires)
        {
            var result = loop ? "loop"
                : rule.Action is "open" or "workspace" && _platform.FullScreen ? "skipped" // nothing is started over a game or a film
                : Automations.Run(rule, _platform);
            Log.Add(new AutomationRun(_platform.Now, rule.Name, result));
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _afterWake?.Dispose();
        _afterDisplay?.Dispose();
        foreach (var watch in _watches.Values) watch.Dispose();
        _watches.Clear();
    }
}

/// <summary>The real PC and dock. Everything it subscribes to is let go again when the handle is disposed.</summary>
internal sealed class WindowsAutomationPlatform(App app, ApplicationPreferences preferences) : IAutomationPlatform
{
    private readonly Dictionary<string, HashSet<nint>> _seen = new(StringComparer.OrdinalIgnoreCase);
    private PrayerFeed? _prayers;
    private bool _explainedWifi;

    private sealed class Handle(Action end) : IDisposable { public void Dispose() => end(); }

    public DateTime Now => DateTime.Now;
    public bool Locked => SessionPause.Paused;
    public bool FullScreen => app.FullScreenAppInFront();
    public AutomationsSettings? Settings => preferences.Current.Automations;
    public void UsbNeedChanged() => app.SyncUsbToasts();

    public AutomationReadings Read(IReadOnlyList<AutomationRule> rules, AutomationSource sources, DateTime now)
    {
        var clock = sources.HasFlag(AutomationSource.Clock);
        bool Uses(string trigger) => rules.Any(r => r.Trigger == trigger);
        string? wifi = null;
        if (clock && Uses("wifi"))
        {
            if (!RadioControls.IsOnWifi()) wifi = "";
            else if (RadioControls.CurrentNetworkName() is { Length: > 0 } name) wifi = name;
            else if (!_explainedWifi)
            {
                _explainedWifi = true;
                Dockhaven.Widgets.Ui.ShowHud("IconWifi", UiText.Get("AutomationsWifiLocation"));
            }
        }
        return new AutomationReadings(now, clock,
            Displays: sources.HasFlag(AutomationSource.Display) ? Dockhaven.Displays.Read().Select(d => d.Key).ToList() : null,
            Wifi: wifi,
            Battery: clock && Uses("battery") ? BatteryStatus.Read()?.Percent : null,
            AppOpen: sources.HasFlag(AutomationSource.Apps) ? IsOpen : null,
            Focusing: sources.HasFlag(AutomationSource.Focus) ? FocusTimer.Started && !FocusTimer.OnBreak : null,
            Prayers: sources.HasFlag(AutomationSource.Prayer) ? _prayers?.Times(now.Date) : null);
    }

    /// <summary>An app stays "open" while a window seen of it exists, so a switch of virtual desktop does not open it again.</summary>
    private bool IsOpen(string target)
    {
        if (!_seen.TryGetValue(target, out var seen)) _seen[target] = seen = [];
        seen.RemoveWhere(window => !WindowPlacement.IsWindow(window));
        seen.UnionWith(app.Tracker.Snapshot.Where(w => w.MatchesTarget(target)).Select(w => w.Handle));
        return seen.Count > 0;
    }

    public IDisposable Watch(AutomationSource source, Action<UsbArrival?> signal)
    {
        var dispatcher = app.Dispatcher;
        void Post() => dispatcher.BeginInvoke(() => signal(null));
        switch (source)
        {
            case AutomationSource.Clock:
                var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(20) };
                timer.Tick += (_, _) => signal(null);
                timer.Start();
                return new Handle(timer.Stop);
            case AutomationSource.Apps:
                EventHandler<IReadOnlyList<TrackedWindow>> windows = (_, _) => signal(null);
                app.Tracker.WindowsChanged += windows;
                return new Handle(() => { app.Tracker.WindowsChanged -= windows; _seen.Clear(); });
            case AutomationSource.Display:
                EventHandler display = (_, _) => Post();
                SystemEvents.DisplaySettingsChanged += display;
                return new Handle(() => SystemEvents.DisplaySettingsChanged -= display);
            case AutomationSource.Focus:
                EventHandler focus = (_, _) => signal(null);
                FocusTimer.Changed += focus;
                return new Handle(() => FocusTimer.Changed -= focus);
            case AutomationSource.Usb:
                Action<UsbArrival> usb = signal;
                UsbDeviceWatcher.Arrived += usb;
                return new Handle(() => UsbDeviceWatcher.Arrived -= usb);
            case AutomationSource.Resume:
                PowerModeChangedEventHandler power = (_, e) => { if (e.Mode == PowerModes.Resume) Post(); };
                SystemEvents.PowerModeChanged += power;
                return new Handle(() => SystemEvents.PowerModeChanged -= power);
            case AutomationSource.Session:
                Action session = Post;
                SessionPause.Changed += session;
                return new Handle(() => SessionPause.Changed -= session);
            case AutomationSource.Prayer:
                var feed = _prayers = new PrayerFeed(app, Post);
                return new Handle(() => { feed.Dispose(); if (_prayers == feed) _prayers = null; });
            default:
                return new Handle(() => { });
        }
    }

    public IDisposable After(TimeSpan wait, Action then)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, app.Dispatcher) { Interval = wait };
        timer.Tick += (_, _) => { timer.Stop(); then(); };
        timer.Start();
        return new Handle(timer.Stop);
    }

    public string Profile(string name)
    {
        if (DockProfileLogic.Clean(preferences.Current.DockProfiles).Profiles?.Any(p => p.Name == name) != true || app.DockProfiles is null) return "missing";
        // The rules' last answer stays as it is, so this profile holds until a profile rule's answer changes.
        app.DockProfiles.Apply(name);
        return preferences.Current.DockProfiles?.Active == name ? "done" : "failed";
    }

    public string Theme(AppTheme theme) => preferences.Current.ThemeBySun ? "skipped"
        : preferences.Save(preferences.Current with { Theme = theme }) is null ? "done" : "failed";

    public string Workspace(string id)
    {
        if (Workspaces.Find(preferences.Current.Workspaces, id) is null) return "missing";
        app.RunWorkspace(id, openAgain: false);
        return "started";
    }

    public string Volume(float level)
    {
        using var endpoint = new AudioEndpoint();
        return Automations.Volume(() => endpoint.Read() is not null, () => endpoint.SetVolume(level));
    }

    public string Awake(int? minutes)
    {
        if (minutes is not { } length) { KeepAwake.Stop(); return "done"; }
        return KeepAwake.Start(length, KeepAwake.ScreenPreference) ? "done" : "failed";
    }

    public string Launch(string target)
    {
        if (InstalledApp.IsShellTarget(target)) InstalledApp.LaunchShellTarget(target);
        else Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        return "done";
    }

    /// <summary>Today's prayer times for the saved city, from the schedule the card and the reminders share.</summary>
    private sealed class PrayerFeed(App app, Action changed) : IDisposable
    {
        private string? _key;
        private IDisposable? _watch;
        private CancellationTokenSource? _wait;

        public IReadOnlyDictionary<string, TimeSpan>? Times(DateTime day)
        {
            var widgets = app.FeaturePreferences.Current.WidgetOptions;
            var (city, country) = (widgets.PrayerCity ?? "", widgets.PrayerCountry ?? "");
            if (city.Length == 0) { Dispose(); return null; }
            var place = PrayerSchedule.LocationFor(app.Prefs.PrayerLocation, city, country);
            var key = PrayerSchedule.KeyFor(day, city, country, PrayerSchedule.LocationKey(place));
            if (key != _key)
            {
                Dispose();
                _key = key;
                _watch = PrayerSchedule.Watch(key, () => _key == key, changed);
                _ = Load(key, PrayerSchedule.CreateFetch(key, day, city, country, place));
            }
            return PrayerSchedule.TryGetCached(key)?.Times;
        }

        private async Task Load(string key, Func<CancellationToken, Task<Dictionary<string, TimeSpan>>> fetch)
        {
            using var wait = new CancellationTokenSource();
            _wait = wait;
            try { await PrayerSchedule.GetAsync(key, fetch, wait.Token); }
            catch (Exception ex) when (PrayerSchedule.IsFetchFailure(ex)) { } // the schedule retries by itself
            finally { if (_wait == wait) _wait = null; }
        }

        public void Dispose()
        {
            _wait?.Cancel();
            _wait = null;
            _watch?.Dispose();
            _watch = null;
            _key = null;
        }
    }
}
