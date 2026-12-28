using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Dockhaven.Services;

public enum SystemCommandId { Lock, Sleep, Hibernate, SignOut, Restart, Shutdown, EmptyRecycleBin, CopyScreenText, QuietMode, Standby, CaptureArea, CaptureWindow, CaptureScreen, ClosePins, CaptureScrolling }

/// <summary>
/// Lock, sleep, hibernate, sign out, restart, shut down and empty the Recycle Bin: one list for Quick Search and the Start menu.
/// Nothing runs from a partial match, only when the user presses Enter or clicks, and every command that closes work or deletes
/// asks first.
/// </summary>
internal sealed record SystemCommand(SystemCommandId Id, string Icon, string Aliases, bool NeedsConfirmation)
{
    internal string Name => UiText.Get("SysCmd_" + Id);
    internal string Question => UiText.Get("SysCmdAsk_" + Id);
}

internal static class WindowsCommands
{
    internal static readonly SystemCommand[] All =
    [
        new(SystemCommandId.Lock, "IconLock", "lock|lock screen|lock pc|kilitle|ekranı kilitle|قفل|قفل الشاشة", false),
        new(SystemCommandId.Sleep, "IconMoon", "sleep|suspend|uyku|uyut|سكون|نوم", false),
        new(SystemCommandId.Hibernate, "IconMoon", "hibernate|hazırda beklet|إسبات|سبات", false),
        new(SystemCommandId.SignOut, "IconExit", "sign out|log out|logoff|log off|oturumu kapat|çıkış yap|تسجيل الخروج|خروج", true),
        new(SystemCommandId.Restart, "IconRefresh", "restart|reboot|yeniden başlat|إعادة التشغيل|أعد التشغيل|اعادة تشغيل", true),
        new(SystemCommandId.Shutdown, "IconBolt", "shut down|shutdown|power off|turn off|kapat|bilgisayarı kapat|إيقاف التشغيل|اغلاق الجهاز|إطفاء", true),
        new(SystemCommandId.EmptyRecycleBin, "IconTrash", "empty recycle bin|empty trash|recycle bin|geri dönüşüm kutusunu boşalt|çöp kutusu|إفراغ سلة المحذوفات|سلة المحذوفات", true),
        new(SystemCommandId.CopyScreenText, "IconClipboard", "copy text from screen|screen text|text extractor|extract text|ocr|read text|ekrandan metin kopyala|ekran metni|metin çıkar|نسخ النص من الشاشة|استخراج النص|نص الشاشة", false),
        new(SystemCommandId.QuietMode, "IconMoon", "quiet mode|do not disturb|dnd|silence notifications|mute notifications|sessiz mod|rahatsız etme|bildirimleri sustur|الوضع الهادئ|عدم الإزعاج|كتم الإشعارات", false),
        new(SystemCommandId.Standby, "IconMonitor", "standby|standby screen|clock screen|bedside|bekleme ekranı|bekleme|saat ekranı|شاشة الاستعداد|استعداد|شاشة الساعة", false),
        new(SystemCommandId.CaptureArea, "IconCamera", "screenshot|capture area|screen capture|snip|annotate|ekran görüntüsü|alan yakala|لقطة شاشة|التقاط منطقة", false),
        new(SystemCommandId.CaptureWindow, "IconCamera", "capture window|window screenshot|pencere görüntüsü|pencere yakala|التقاط نافذة|لقطة نافذة", false),
        new(SystemCommandId.CaptureScreen, "IconCamera", "capture screen|full screen screenshot|tam ekran görüntüsü|ekranı yakala|التقاط الشاشة|لقطة كاملة", false),
        new(SystemCommandId.ClosePins, "IconClose", "close pinned captures|unpin|remove pins|sabitlenen görüntüleri kapat|sabitlemeyi kaldır|إغلاق اللقطات المثبتة|إلغاء التثبيت", false),
        new(SystemCommandId.CaptureScrolling, "IconCamera", "scrolling capture|scrolling screenshot|capture a scrolling window|kaydırarak yakala|kayan ekran görüntüsü|التقاط بالتمرير|لقطة شاشة طويلة", false)
    ];

    /// <summary>The Start menu's Power button: these four in this order, under the names that menu uses (UiText keys).</summary>
    internal static readonly (SystemCommandId Id, string Label)[] PowerMenu =
    [
        (SystemCommandId.SignOut, "RemovalPowerLogOff"),
        (SystemCommandId.Sleep, "SysCmd_Sleep"),
        (SystemCommandId.Restart, "SysCmd_Restart"),
        (SystemCommandId.Shutdown, "RemovalPowerOff")
    ];

    /// <summary>The commands this PC offers: hibernate only when Windows has it turned on.</summary>
    internal static IEnumerable<SystemCommand> Available() => Available(HibernateAllowed());

    internal static IEnumerable<SystemCommand> Available(bool hibernate) => All.Where(c => hibernate || c.Id != SystemCommandId.Hibernate);

    internal static IEnumerable<(SystemCommand Command, string Title, int Rank)> Find(string query, CompareInfo compare, IEnumerable<SystemCommand>? commands = null)
    {
        if (query.Length < 2 || !query.Any(char.IsLetterOrDigit)) yield break;
        foreach (var command in commands ?? Available())
        {
            var title = command.Name;
            var rank = SettingsCatalog.RankName(title, command.Aliases, query, compare);
            if (rank != int.MaxValue) yield return (command, title, rank);
        }
    }

    /// <summary>The arguments for shutdown.exe, or null for commands that do not use it.</summary>
    internal static string? ShutdownArguments(SystemCommandId id) => id switch
    {
        SystemCommandId.SignOut => "/l",
        SystemCommandId.Restart => "/r /t 0",
        SystemCommandId.Shutdown => "/s /t 0",
        _ => null
    };

    /// <summary>Asks if needed, then runs. Returns false when the user said no or Windows refused.</summary>
    internal static bool Run(SystemCommand command)
    {
        if (command.NeedsConfirmation)
        {
            var app = (App)System.Windows.Application.Current;
            if (!GlassDialog.Confirm(command.Name, command.Question, app.T("Yes", "نعم"), app.T("No", "لا"))) return false;
        }
        try
        {
            switch (command.Id)
            {
                case SystemCommandId.Lock: return LockWorkStation();
                // The window that was just closed (Quick Search, Start) needs a moment to fade out, or it would be in the picture.
                case SystemCommandId.CopyScreenText: ScreenTextGrab.Start(delayMs: 400); return true;
                case SystemCommandId.CaptureArea: CaptureEditorWindow.Capture(CaptureKind.Area, delayMs: 400); return true;
                case SystemCommandId.CaptureWindow: CaptureEditorWindow.Capture(CaptureKind.Window, delayMs: 400); return true;
                case SystemCommandId.CaptureScreen: CaptureEditorWindow.Capture(CaptureKind.Screen, delayMs: 400); return true;
                case SystemCommandId.CaptureScrolling: CaptureEditorWindow.Capture(CaptureKind.Scrolling, delayMs: 400); return true;
                case SystemCommandId.ClosePins: PinnedCaptureWindow.CloseAll(); return true;
                case SystemCommandId.Standby: StandbyWindow.OpenByPerson(); return true;
                case SystemCommandId.QuietMode: Notifications.QuietMode.Toggle(); return true;
                case SystemCommandId.Sleep: SetSuspendState(false, false, false); return true;
                case SystemCommandId.Hibernate: SetSuspendState(true, false, false); return true;
                case SystemCommandId.EmptyRecycleBin:
                    // 0x1 no Windows question (ours was the question), 0x4 no sound.
                    _ = SHEmptyRecycleBin(0, null, 0x1 | 0x4);
                    return true;
                default:
                    using (Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe"), ShutdownArguments(command.Id)!)
                        { UseShellExecute = false, CreateNoWindow = true })) { }
                    return true;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLog.Write($"System command {command.Id} failed: {ex.Message}");
            return false;
        }
    }

    internal static bool HibernateAllowed()
    {
        try { return IsPwrHibernateAllowed(); }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return false; }
    }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool LockWorkStation();
    [DllImport("powrprof.dll")] [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate, [MarshalAs(UnmanagedType.U1)] bool force,
        [MarshalAs(UnmanagedType.U1)] bool wakeupEventsDisabled);
    [DllImport("powrprof.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool IsPwrHibernateAllowed();
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBin(nint window, string? root, uint flags);
}
