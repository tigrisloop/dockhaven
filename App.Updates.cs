using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;
using Velopack;

namespace Dockhaven;

public partial class App
{
    private bool _checkingUpdate;
    private DeElevatedLauncher? _updateHandoff;
    private bool _deferScheduledUpdate;
    private Version? _failedUpdateOnRestart;
    private static string UpdateDirectory => Path.Combine(DataDirectory, "updates");

    /// <summary>Newest release found by the last check (null when up to date or not checked yet).</summary>
    internal string? AvailableUpdate { get; private set; }
    internal DateTime? LastUpdateCheck { get; private set; }
    internal event Action? UpdateStateChanged;

    /// <summary>Whether a release is announced: once per version, only when notifications are on.</summary>
    internal static bool ShouldAnnounce(Preferences prefs, string version) =>
        prefs.UpdateNotify && prefs.NotifiedUpdate != version;

    internal static bool ShouldCheckUpdates(Preferences prefs, bool background) =>
        !background || prefs.UpdateNotify || prefs.AutoUpdate;

    private void CompleteFirstInstall(bool migrated)
    {
        try
        {
            if (!migrated && !Preferences.HasSavedSettings)
            {
                var options = GlassDialog.InstallOptions();
                if (options.ReplaceTaskbar)
                {
                    using var defaults = typeof(App).Assembly.GetManifestResourceStream("taskbar-defaults.json")!;
                    using var reader = new StreamReader(defaults);
                    Prefs.ReplaceTaskbar = Preferences.Parse(reader.ReadToEnd())!.ReplaceTaskbar;
                    Prefs.MakeConsistent();
                }
                Prefs.Save();
                if (options.Startup) Preferences.SetStartup(true);
            }
            File.Delete(AppInstallation.SetupPending);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppLog.Write($"Could not save first-run choices: {ex.GetType().Name}.");
            MessageBox.Show(UiText.Get("InstallOptionsFailed"), Preferences.AppName);
        }
    }

    private async Task CheckForUpdatesAfterStartupAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(20));
        bool shortRetry = false;
        while (!_exiting)
        {
            _deferScheduledUpdate = false;
            await CheckForUpdatesAsync(background: true);
            shortRetry = !shortRetry && _deferScheduledUpdate;
            await Task.Delay(shortRetry ? TimeSpan.FromMinutes(10) : TimeSpan.FromHours(6));
        }
    }

    internal async Task CheckForUpdatesAsync(Window? owner = null, bool background = false)
    {
        if (_exiting || !ShouldCheckUpdates(Prefs, background)) return;
        if (AppInstallation.IsInstalled)
        {
            await CheckVelopackUpdatesAsync(owner, background);
            return;
        }
        MessageBoxResult Show(string message, MessageBoxButton buttons = MessageBoxButton.OK)
        {
            var defaultResult = buttons == MessageBoxButton.YesNo ? MessageBoxResult.No : MessageBoxResult.OK;
            return owner?.IsVisible == true
                ? MessageBox.Show(owner, message, "Dockhaven", buttons, MessageBoxImage.None, defaultResult)
                : MessageBox.Show(message, "Dockhaven", buttons, MessageBoxImage.None, defaultResult);
        }

        bool DeferAutomaticUpdate()
        {
            // A running copy or move must finish before Dockhaven restarts.
            if (Files.FileOperations.HasBackgroundWork)
            {
                if (background) _deferScheduledUpdate = true;
                else Show(T("A file copy or move is still running. Try the update again when it finishes.",
                    "ما زال نسخ أو نقل ملفات قيد التنفيذ. أعد محاولة التحديث بعد انتهائه."));
                return true;
            }
            if (!background) return false;
            if (!Prefs.AutoUpdate) return true;
            if (!NotificationBanner.IsFullScreenAppInFront()) return false;
            _deferScheduledUpdate = true;
            return true;
        }

        if (_exiting) return;
        var scope = ReleaseUpdate.GetInstallScope(Environment.ProcessPath, out bool uncertain, out bool ambiguous);
        if (scope is null)
        {
            if (!background && uncertain) Show(UiText.Get(ambiguous ? "AboutUpdateScopeConflict" : "AboutUpdateScopeUnknown"));
            else if (owner is not null) Show(UiText.Get("UpdateNotInstalled"));
            return;
        }
        if (!ReleaseUpdate.IsRepository(ReleaseUpdate.Repository))
        {
            Show(T("This build has no update feed. Install a Dockhaven release from GitHub to receive updates.",
                "لا يحتوي هذا الإصدار على مصدر تحديثات. ثبّت إصدار Dockhaven من GitHub لتلقي التحديثات."));
            return;
        }
        if (_checkingUpdate)
        {
            if (owner is not null) Show(T("An update check is in progress.", "جارٍ التحقق من التحديثات."));
            return;
        }

        _checkingUpdate = true;
        var approved = false;
        var elevated = false;
        DeElevatedLauncher? helper = null;
        try
        {
            elevated = DeElevatedLauncher.IsElevated();
            helper = await DeElevatedLauncher.ConnectAsync(elevated);
            var offer = await helper.ReadOfferAsync();
            if (_exiting) return;
            LastUpdateCheck = DateTime.Now;
            AvailableUpdate = offer?.ToString();
            UpdateStateChanged?.Invoke();
            if (offer is null)
            {
                if (owner is not null) Show(T("Dockhaven is up to date.", "لديك أحدث إصدار من Dockhaven."));
                return;
            }
            var version = offer.ToString();
            if (background)
            {
                if (ShouldAnnounce(Prefs, version))
                {
                    Change(() => Prefs.NotifiedUpdate = version);
                    Widgets.Ui.ShowHud("IconBell", T("Dockhaven {0} is available. Open Settings, App options to update.",
                        "يتوفر Dockhaven {0}. افتح الإعدادات ثم خيارات التطبيق للتحديث.").Replace("{0}", version));
                }
                var failed = _failedUpdateOnRestart ?? DeElevatedLauncher.ReadFailedVersion(UpdateDirectory);
                if (!ReleaseUpdate.CanPrepare(background, scope.Value, offer, failed) || DeferAutomaticUpdate()) return;
            }
            else
            {
                var prompt = T($"Dockhaven {offer} is available. Download it and restart Dockhaven to install?",
                    $"يتوفر Dockhaven {offer}. هل تريد تنزيله وإعادة تشغيل Dockhaven لتثبيته؟");
                if (Show(prompt, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                if (DeferAutomaticUpdate()) return; // a copy or move is running: say so before downloading, not after
            }
            if (_exiting) return;
            approved = true;
            await helper.PrepareAsync(background);
            if (_exiting || DeferAutomaticUpdate()) return;
            if (TryExitForUpdate(helper)) helper = null; // OnExit now owns the pipe.
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or
            JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OperationCanceledException or Win32Exception)
        {
            AppLog.Write($"Update failed: {ex.GetType().Name}: {ex.Message}");
            if (!_exiting && !background && (owner is not null || approved) && DeElevatedLauncher.FailureTextKey(ex, approved ? scope : null, elevated) is { } reasonKey)
                Show(UiText.Get(reasonKey));
            else if (!_exiting && !background && (owner is not null || approved))
                Show(elevated
                    ? T("Dockhaven could not hand off the update to your standard Windows session. Reopen Dockhaven without administrator privileges and try again.",
                        "تعذّر تمرير التحديث إلى جلسة Windows العادية. أعد فتح Dockhaven دون صلاحيات المسؤول وحاول مجددًا.")
                    : T("Dockhaven could not check or prepare the update. Try again from About Dockhaven.",
                        "تعذّر على Dockhaven التحقق من التحديث أو تجهيزه. أعد المحاولة من نافذة «عن Dockhaven»."));
        }
        finally
        {
            helper?.Dispose();
            _checkingUpdate = false;
        }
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
        if (DeElevatedLauncher.IsElevated()) { Show(UiText.Get("UpdateReopenStandard")); return; }
        var repository = ReleaseUpdate.Repository!;
        _checkingUpdate = true;
        Window? progress = null;
        try
        {
            var manager = new UpdateManager(new VerifiedGitHubUpdates(repository, new(repository, ReleaseUpdate.Client)));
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

            bool CanRestart() => !Files.FileOperations.HasBackgroundWork &&
                (!background || (Prefs.AutoUpdate && !NotificationBanner.IsFullScreenAppInFront()));

            if (!background && !CanRestart()) { Show(UiText.Get("UpdateTransferInProgress")); return; }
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
                _deferScheduledUpdate = background && Prefs.AutoUpdate;
                return;
            }

            _exiting = true;
            var dock = _featureDock;
            dock?.Close();
            if (_featureDock is not null) { _exiting = false; return; }
            try { manager.WaitExitThenApplyUpdates(target, silent: background, restartArgs: ["--restart"]); }
            catch
            {
                _exiting = false;
                if (dock is not null) SyncDisplays();
                throw;
            }
            Shutdown();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Write($"Velopack update failed: {ex.GetType().Name}.");
            Show(UiText.Get("UpdatePrepareFailed"));
        }
        finally { _checkingUpdate = false; }
    }

    private bool TryExitForUpdate(DeElevatedLauncher helper)
    {
        _exiting = true;
        var dock = _featureDock;
        dock?.Close();
        if (_featureDock is not null)
        {
            _restartRequested = false;
            _exiting = false;
            return false;
        }

        try { helper.CommitShutdown(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException or
            UnauthorizedAccessException or Win32Exception)
        {
            // The full dock accepted close, but the app has not shut down. Put the dock back if
            // the standard session disappeared or its helper stopped accepting the handoff.
            _exiting = false;
            if (dock is not null) SyncDisplays();
            throw;
        }
        _updateHandoff = helper;
        Shutdown();
        return true;
    }

    private async Task RunStandardUpdateHelperAsync(string pipe, uint parent, uint shell)
    {
        try { await DeElevatedLauncher.RunHelperAsync(pipe, parent, shell); Shutdown(); }
        catch (Exception ex)
        {
            // Any failure ends this windowless helper; it must never linger without a window.
            AppLog.Write($"Standard-user update helper failed: {ex.Message}");
            Shutdown(1);
        }
    }

    private async Task FinishUpdateRestartAsync()
    {
        try
        {
            // Elevated with a standard token available: this is not the restarted copy. Elevated without one (UAC off) restarts elevated, so it only cleans up.
            var elevatedNow = DeElevatedLauncher.IsElevated();
            if ((elevatedNow && DeElevatedLauncher.CanDeElevate()) || !ReleaseUpdate.TryParseBuildVersion(AboutWindow.Version, out var running)) return;
            bool updated = DeElevatedLauncher.TakeMarker(UpdateDirectory, running, DateTimeOffset.UtcNow, out bool wasElevated);
            // Staged files are removed at every start; the helper's lock and open EXE keep a live handoff safe.
            _ = DeElevatedLauncher.CleanStagedUpdateAsync(UpdateDirectory);
            if (!updated || !wasElevated || elevatedNow) return;
        }
        catch (Win32Exception ex) { AppLog.Write($"Could not check update restart notice: {ex.Message}"); return; }

        for (int attempt = 0; attempt < 10 && !_exiting && FeatureDock is not null && Widgets.Ui.HudHandler is null; attempt++)
            await Task.Delay(TimeSpan.FromSeconds(1));
        if (_exiting) return;
        var notice = T("Dockhaven updated and restarted without administrator rights. Use Run as administrator to elevate again.",
            "تم تحديث Dockhaven وإعادة تشغيله دون صلاحيات المسؤول. اختر «تشغيل كمسؤول» لرفع الصلاحيات مرة أخرى.");
        if (Widgets.Ui.HudHandler is not null) Widgets.Ui.ShowHud("IconBell", notice);
        else MessageBox.Show(notice, "Dockhaven");
    }
}
