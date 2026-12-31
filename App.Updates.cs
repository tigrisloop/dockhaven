using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Services;
using Velopack;
using Velopack.Sources;

namespace Dockhaven;

public partial class App
{
    private bool _checkingUpdate;
    private DispatcherTimer? _updateTimer;

    /// <summary>Newest release found by the last check (null when up to date or not checked yet).</summary>
    internal string? AvailableUpdate { get; private set; }
    internal DateTime? LastUpdateCheck { get; private set; }
    internal event Action? UpdateStateChanged;

    /// <summary>Whether a release is announced: once per version, only when notifications are on.</summary>
    internal static bool ShouldAnnounce(Preferences prefs, string version) =>
        prefs.UpdateNotify && prefs.NotifiedUpdate != version;

    internal static bool ShouldCheckUpdates(Preferences prefs, bool background) =>
        !background || prefs.UpdateNotify || prefs.AutoUpdate;

    private void CompleteFirstInstall()
    {
        if (!AppInstallation.IsInstalled) return;
        try
        {
            FirstRun.Run(AppInstallation.SetupPending, _firstInstalledRun, DataDirectory, Preferences.StartsAtLogin,
                () => { var choice = GlassDialog.InstallOptions(); return _exiting ? null : choice; },
                choice =>
                {
                    if (choice.ReplaceTaskbar)
                    {
                        using var defaults = typeof(App).Assembly.GetManifestResourceStream("taskbar-defaults.json")!;
                        using var reader = new StreamReader(defaults);
                        Prefs.ReplaceTaskbar = Preferences.Parse(reader.ReadToEnd())!.ReplaceTaskbar;
                        Prefs.MakeConsistent();
                    }
                    Prefs.Save();
                    if (choice.Startup) Preferences.SetStartup(true);
                });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppLog.Write($"Could not save first-run choices: {ex.GetType().Name}.");
            MessageBox.Show(UiText.Get("InstallOptionsFailed"), Preferences.AppName);
        }
    }

    private void SyncUpdateSchedule()
    {
        if (_exiting || Smoke || !ShouldCheckUpdates(Prefs, background: true) || !ReleaseUpdate.IsRepository(ReleaseUpdate.Repository))
        {
            _updateTimer?.Stop();
            _updateTimer = null;
            return;
        }
        if (_updateTimer is not null) return;
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(20) };
        timer.Tick += (_, _) =>
        {
            timer.Interval = TimeSpan.FromHours(6);
            _ = CheckForUpdatesAsync(background: true);
        };
        _updateTimer = timer;
        timer.Start();
    }

    internal async Task CheckForUpdatesAsync(Window? owner = null, bool background = false)
    {
        if (_exiting || !ShouldCheckUpdates(Prefs, background)) return;
        if (AppInstallation.IsInstalled)
        {
            await CheckVelopackUpdatesAsync(owner, background);
            return;
        }
        if (background) return; // only a copy Setup installed can update itself
        if (owner?.IsVisible == true) MessageBox.Show(owner, UiText.Get("UpdateNoFeed"), Preferences.AppName);
        else MessageBox.Show(UiText.Get("UpdateNoFeed"), Preferences.AppName);
    }

    private async Task CheckVelopackUpdatesAsync(Window? owner, bool background)
    {
        void Show(string text)
        {
            if (background) return;
            if (owner?.IsVisible == true) MessageBox.Show(owner, text, Preferences.AppName);
            else MessageBox.Show(text, Preferences.AppName);
        }

        if (_checkingUpdate) { Show(UiText.Get("UpdateChecking")); return; }
        if (!ReleaseUpdate.IsRepository(ReleaseUpdate.Repository)) { Show(UiText.Get("UpdateNoFeed")); return; }
        if (AppInstallation.IsElevated()) { Show(UiText.Get("UpdateReopenStandard")); return; }
        var repository = ReleaseUpdate.Repository!;
        _checkingUpdate = true;
        Window? progress = null;
        try
        {
            IUpdateSource source = new VerifiedGitHubUpdates(repository, new(repository, ReleaseUpdate.Client));
#if DOCKHAVEN_VELOPACK_QA
            if (Environment.GetEnvironmentVariable("DOCKHAVEN_QA_LOCAL_FEED") is { Length: > 0 } feed)
                source = new SimpleFileSource(new DirectoryInfo(feed));
#endif
            var manager = new UpdateManager(source);
            var update = await manager.CheckForUpdatesAsync();
            if (_exiting) return;
            var target = update?.TargetFullRelease;
            LastUpdateCheck = DateTime.Now;
            AvailableUpdate = target?.Version.ToString();
            UpdateStateChanged?.Invoke();
            if (update is null || target is null) { Show(UiText.Format("UpdateUpToDate", AboutWindow.Version)); return; }

            if (background)
            {
                if (ShouldAnnounce(Prefs, AvailableUpdate!))
                {
                    Change(() => Prefs.NotifiedUpdate = AvailableUpdate!);
                    Widgets.Ui.ShowHud("IconBell", UiText.Format("UpdateAvailableHud", AvailableUpdate!));
                }
                if (!Prefs.AutoUpdate) return;
            }
            else if (!GlassDialog.Confirm(Preferences.AppName, UiText.Format("UpdatePrompt", AvailableUpdate!,
                AboutWindow.Version, (target.Size + 1048575) / 1048576), UiText.Get("ClickOk"), UiText.Get("WifiCancel"), owner: owner)) return;

            bool CanRestart() => !DisplayMode.GuardRuns() && !Files.FileOperations.HasBackgroundWork && !VoiceRecorder.Unsaved &&
                (!background || (Prefs.AutoUpdate && !NotificationBanner.IsFullScreenAppInFront()));

            if (!CanRestart()) { Show(UiText.Get("UpdateTransferInProgress")); return; }
            AppInstallation.VerifyDefaultDestination();
            if (!AppInstallation.HasNoRedirects(AppInstallation.Current) ||
                !AppInstallation.HasNoRedirects(Path.Combine(AppInstallation.Root, "Update.exe"))) throw new InvalidDataException();
            await VerifiedGitHubUpdates.CheckCachedPackageAsync(Path.Combine(AppInstallation.Root, "packages"), target);
            using var cancel = new CancellationTokenSource();
            Action<int>? report = null;
            if (!background)
            {
                var label = new TextBlock { Margin = new Thickness(18), Text = UiText.Format("UpdateDownloading", 0) };
                AutomationProperties.SetName(label, label.Text);
                progress = new Window { Title = Preferences.AppName, Content = label, SizeToContent = SizeToContent.WidthAndHeight,
                    ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterScreen };
                AutomationProperties.SetName(progress, label.Text);
                if (owner?.IsVisible == true) { progress.Owner = owner; progress.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
                progress.Closed += (_, _) => cancel.Cancel();
                progress.Show();
                report = value => Dispatcher.BeginInvoke(() =>
                {
                    label.Text = UiText.Format("UpdateDownloading", value);
                    AutomationProperties.SetName(label, label.Text);
                });
            }
            try { await manager.DownloadUpdatesAsync(update, report, cancel.Token); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return; }
            finally { if (progress?.IsVisible == true) progress.Close(); }
            if (_exiting) return;
            if (!CanRestart())
            {
                Show(UiText.Get("UpdateTransferInProgress"));
                return;
            }

            _exiting = true;
            var dock = _featureDock;
            dock?.Close();
            var why = $"installing update {target.Version}";
            var askedBy = background ? "the automatic update" : "the user (check for updates)";
            if (_featureDock is not null) { Exits?.StaysOpen(why, askedBy); _exiting = false; return; }
            try { manager.WaitExitThenApplyUpdates(target, silent: background, restartArgs: ["--restart"]); }
            catch
            {
                _exiting = false;
                if (dock is not null) SyncDisplays();
                throw;
            }
            ShutDownFor(why, askedBy, "yes, the updater starts the new version");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Write($"Velopack update failed: {ex.GetType().Name}.");
            Show(UiText.Get("UpdatePrepareFailed"));
        }
        finally { _checkingUpdate = false; }
    }

}
