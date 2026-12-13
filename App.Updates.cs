using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using Dockhaven.Services;

namespace Dockhaven;

public partial class App
{
    private bool _checkingUpdate;
    private string? _updateInstaller;
    private DeElevatedLauncher? _elevatedUpdate;
    private bool _deferScheduledUpdate;
    private static string UpdateDirectory => Path.Combine(DataDirectory, "updates");

    /// <summary>Newest release found by the last check (null when up to date or not checked yet).</summary>
    internal string? AvailableUpdate { get; private set; }
    internal DateTime? LastUpdateCheck { get; private set; }
    internal event Action? UpdateStateChanged;

    /// <summary>Whether a release is announced: once per version, only when notifications are on.</summary>
    internal static bool ShouldAnnounce(Preferences prefs, string version) =>
        prefs.UpdateNotify && prefs.NotifiedUpdate != version;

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
            if (Files.TransferList.HasActiveJobs)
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
        if (!ReleaseUpdate.IsInstalled())
        {
            if (owner is not null) Show(T("Update this portable copy with the matching local release files.",
                "حدّث هذه النسخة المحمولة باستخدام ملفات الإصدار المحلي المطابقة."));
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
        string? partial = null;
        try
        {
            elevated = DeElevatedLauncher.IsElevated();
            ReleaseUpdate? update = null;
            Version? offer;
            if (elevated)
            {
                helper = await DeElevatedLauncher.ConnectAsync();
                offer = await helper.ReadOfferAsync();
            }
            else
            {
                using var fixture = Checks.OpenLocalUpdateFixture();
                var running = Version.Parse(AboutWindow.Version);
                update = fixture is null ? await ReleaseUpdate.CheckAsync(ReleaseUpdate.Repository!, running, installed: true) :
                    await ReleaseUpdate.CheckAsync(fixture, ReleaseUpdate.Repository!, running, installed: true);
                offer = update?.Version;
            }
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
                if (DeferAutomaticUpdate()) return;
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
            if (helper is not null)
            {
                await helper.PrepareAsync(background);
                if (_exiting || DeferAutomaticUpdate()) return;
                if (TryExitForElevatedUpdate(helper)) helper = null; // OnExit now owns the pipe.
                return;
            }

            partial = Path.Combine(UpdateDirectory, $"download-{Guid.NewGuid():N}.tmp");
            using (var fixture = Checks.OpenLocalUpdateFixture())
            {
                if (fixture is null) await update!.DownloadAsync(partial);
                else await update!.DownloadAsync(fixture, partial);
            }
            if (_exiting || DeferAutomaticUpdate()) return;
            var installer = Path.Combine(UpdateDirectory, "Dockhaven-Setup.exe");
            File.Move(partial, installer, overwrite: true);
            _updateInstaller = installer;
            ExitDock();
            if (!_exiting) _updateInstaller = null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or
            JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OperationCanceledException or Win32Exception)
        {
            AppLog.Write($"Update failed: {ex.Message}");
            if (!_exiting && !background && (owner is not null || approved))
                Show(elevated
                    ? T("Dockhaven could not hand off the update to your standard Windows session. Reopen Dockhaven without administrator privileges and try again.",
                        "تعذّر تمرير التحديث إلى جلسة Windows العادية. أعد فتح Dockhaven دون صلاحيات المسؤول وحاول مجددًا.")
                    : T("Dockhaven could not check or prepare the update. Try again from About Dockhaven.",
                        "تعذّر على Dockhaven التحقق من التحديث أو تجهيزه. أعد المحاولة من نافذة «عن Dockhaven»."));
        }
        finally
        {
            helper?.Dispose();
            if (ReferenceEquals(_elevatedUpdate, helper)) _elevatedUpdate = null;
            if (partial is not null) DeElevatedLauncher.TryDelete(partial);
            _checkingUpdate = false;
        }
    }

    private bool TryExitForElevatedUpdate(DeElevatedLauncher helper)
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
        _elevatedUpdate = helper;
        Shutdown();
        return true;
    }

    private async Task RunStandardUpdateHelperAsync(string pipe, uint parent, uint shell)
    {
        try { await DeElevatedLauncher.RunHelperAsync(pipe, parent, shell); Shutdown(); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or
            JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OperationCanceledException or
            Win32Exception or WaitHandleCannotBeOpenedException)
        {
            AppLog.Write($"Standard-user update helper failed: {ex.Message}");
            Shutdown(1);
        }
    }

    private async Task ShowUpdateRestartNoticeAsync()
    {
        try
        {
            if (DeElevatedLauncher.IsElevated() || !Version.TryParse(AboutWindow.Version, out var running) ||
                !DeElevatedLauncher.TakeMarker(UpdateDirectory, running, DateTimeOffset.UtcNow)) return;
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

    private bool StartUpdateInstaller(string installer)
    {
        try
        {
            var start = new ProcessStartInfo(installer) { UseShellExecute = true };
            foreach (var argument in DeElevatedLauncher.InstallerArguments(Path.GetDirectoryName(Environment.ProcessPath)!))
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            if (process is not null) return true;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            AppLog.Write($"Could not start update installer: {ex.Message}");
        }
        MessageBox.Show(T("The update installer could not start. Dockhaven will reopen.",
            "تعذّر بدء تثبيت التحديث. سيُفتح Dockhaven من جديد."), "Dockhaven");
        return false;
    }
}
