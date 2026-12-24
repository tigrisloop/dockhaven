using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using Dockhaven.Services;

namespace Dockhaven;

public partial class App
{
    private bool _migrationAttempted;

    private async Task CheckInnoMigrationAsync(Window? owner, bool background)
    {
        if (_checkingUpdate || (background && _migrationAttempted)) return;
        var executable = Environment.ProcessPath;
        var scope = ReleaseUpdate.GetInstallScope(executable, out var uncertain, out _);
        var action = InnoMigration.Decide(AppInstallation.IsInstalled, ReleaseUpdate.IsRepository(ReleaseUpdate.Repository), scope, uncertain);
        if (action == MigrationAction.None || executable is null)
        {
            if (!background) ShowMigrationMessage(UiText.Get("UpdateNoFeed"), owner);
            return;
        }

        _checkingUpdate = true;
        _migrationAttempted = true;
        try
        {
            if (action == MigrationAction.Unsafe) throw new InvalidDataException();
            var oldExe = ReleaseUpdate.CanonicalPath(executable);
            if (action != MigrationAction.Move)
            {
                if (background && InnoMigration.WasNotified(action)) return;
                var notice = action == MigrationAction.AllUsersNotice ? "MigrationAllUsers" : "MigrationPortable";
                if (!GlassDialog.Confirm(Preferences.AppName, UiText.Get(notice), UiText.Get("MigrationInstall"),
                    UiText.Get("WifiCancel"), owner: owner))
                {
                    InnoMigration.MarkNotified(action);
                    return;
                }
            }
            if (InnoMigration.IsElevated()) throw new UnauthorizedAccessException();
            if (Files.FileOperations.HasBackgroundWork) { ShowMigrationMessage(UiText.Get("UpdateTransferInProgress"), owner); return; }
            if (background && NotificationBanner.IsFullScreenAppInFront()) { _migrationAttempted = false; return; }
            if (!ReleaseUpdate.TryParseBuildVersion(AboutWindow.Version, out var version) ||
                (action == MigrationAction.Move && InnoMigration.GetUninstaller(oldExe) is null)) throw new InvalidDataException();

            await InnoMigration.InstallAsync(ReleaseUpdate.Repository!, version);
            if (_exiting || Files.FileOperations.HasBackgroundWork || Services.VoiceRecorder.Unsaved) return;
            if (!InnoMigration.HasCompleteInstallation()) throw new IOException();

            _exiting = true;
            var dock = _featureDock;
            dock?.Close();
            const string why = "moving to the new installation", askedBy = "the one-time migration from the old installer";
            if (_featureDock is not null) { Exits?.StaysOpen(why, askedBy); _exiting = false; return; }
            try
            {
                InnoMigration.SavePendingMigration(action, oldExe);
                var attempt = Guid.NewGuid();
                using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, InnoMigration.ReadyEvent(attempt));
                using var next = InnoMigration.Start(AppInstallation.Stub, "--restart", InnoMigration.RestartSwitch, attempt.ToString("N"));
                if (!await Task.Run(() => ready.WaitOne(TimeSpan.FromSeconds(15)))) throw new IOException();
                if (Files.FileOperations.HasBackgroundWork) throw new IOException();
            }
            catch
            {
                _exiting = false;
                if (dock is not null) SyncDisplays();
                throw;
            }
            ShutDownFor(why, askedBy, "yes, the new copy is already started");
        }
        catch (Exception ex) when (IsMigrationFailure(ex)) { ReportMigrationFailure(ex, owner); }
        finally { _checkingUpdate = false; }
    }

    private async Task FinishInnoMigrationAsync()
    {
        try
        {
            if (InnoMigration.IsElevated()) throw new UnauthorizedAccessException();
            InnoMigration.VerifyDefaultDestination();
            var pending = InnoMigration.PendingCleanup;
            if (!InnoMigration.HasNoRedirects(pending) || new FileInfo(pending).Length > 8192 ||
                File.ReadAllLines(pending) is not [var text, var executable] ||
                !Enum.TryParse<MigrationAction>(text, out var action) ||
                action is not (MigrationAction.Move or MigrationAction.AllUsersNotice or MigrationAction.PortableNotice) ||
                !InnoMigration.IsLocalPath(executable) || !InnoMigration.HasNoRedirects(executable) ||
                (action != MigrationAction.PortableNotice &&
                    !InnoMigration.SafeOldLocation(executable, DataFolder.DefaultRoot, DataFolder.Root, AppInstallation.Root)))
                throw new InvalidDataException();

            var scope = ReleaseUpdate.GetInstallScope(executable, out var uncertain, out _);
            if (uncertain) throw new InvalidDataException();
            if (action == MigrationAction.Move)
            {
                if (scope == InstallScope.AllUsers) throw new InvalidDataException();
                if (InnoMigration.GetUninstaller(executable) is { } uninstaller)
                {
                    Preferences.MoveInstalledStartup(executable, AppInstallation.Stub);
                    using var locked = File.Open(uninstaller, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    using var process = InnoMigration.Start(uninstaller, "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART");
                    using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5));
                    await process.WaitForExitAsync(deadline.Token);
                    if (process.ExitCode != 0 || InnoMigration.GetUninstaller(executable) is not null) throw new IOException();
                    if (Prefs.ReplaceTaskbar) _featureDock?.StartReplacementMode();
                }
                File.Delete(pending);
                var message = UiText.Get("MigrationSuccess");
                if (Widgets.Ui.HudHandler is not null) Widgets.Ui.ShowHud("IconBell", message);
                else ShowMigrationMessage(message);
            }
            else
            {
                if (action == MigrationAction.AllUsersNotice)
                {
                    if (scope == InstallScope.AllUsers) Preferences.MoveInstalledStartup(executable, AppInstallation.Stub);
                    using var apps = Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
                }
                else if (scope is null) Preferences.MoveInstalledStartup(executable, AppInstallation.Stub);
                InnoMigration.MarkNotified(action);
                File.Delete(pending);
            }
        }
        catch (Exception ex) when (IsMigrationFailure(ex)) { ReportMigrationFailure(ex); }
    }

    private static bool IsMigrationFailure(Exception exception) => exception is IOException or UnauthorizedAccessException or
        InvalidDataException or HttpRequestException or Win32Exception or OperationCanceledException or System.Security.SecurityException or
        System.Text.Json.JsonException or System.Xml.XmlException or InvalidOperationException or ArgumentException or KeyNotFoundException;

    private static void ReportMigrationFailure(Exception error, Window? owner = null)
    {
        AppLog.Write($"Inno migration deferred: {error.GetType().Name}.");
        ShowMigrationMessage(UiText.Get(error switch
        {
            UnauthorizedAccessException => "UpdateReopenStandard",
            InvalidDataException => "MigrationUnsafe",
            HttpRequestException or OperationCanceledException => "MigrationDownloadFailed",
            _ => "MigrationFailed"
        }), owner);
    }

    private static void ShowMigrationMessage(string message, Window? owner = null)
    {
        if (owner?.IsVisible == true) MessageBox.Show(owner, message, Preferences.AppName);
        else MessageBox.Show(message, Preferences.AppName);
    }
}
