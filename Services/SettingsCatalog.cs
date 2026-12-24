using System.Globalization;
using System.IO;

namespace Dockhaven.Services;

internal enum SettingsKind { WindowsSettings, ControlPanel, Tool, Command, Workspace, Plugin, Dockhaven }

/// <summary>One Windows Settings page, Control Panel item or administrative tool. The display name is the UiText key "SetItem_" + Id.</summary>
internal sealed record SettingsItem(string Id, SettingsKind Kind, string File, string Icon, string Aliases, int MinBuild = 0)
{
    internal string Name => UiText.Get("SetItem_" + Id);

    /// <summary>What is opened: an ms-settings: page as it is, a tool as its full path in the Windows system folder.</summary>
    internal string Target => File.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) || File.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
        ? File : System.IO.Path.Combine(Environment.SystemDirectory, File);

    internal string AliasText => Aliases.Replace('|', ' ');
}

/// <summary>
/// The one list of Windows Settings pages, Control Panel items and tools that Quick Search and the Start menu search both use.
/// It is curated (the shell's "All Control Panel Items" folder cannot be listed reliably from a normal process), and it only offers
/// what exists on this PC: a page that needs a newer Windows build, or a tool that is not installed, is left out.
/// </summary>
internal static class SettingsCatalog
{
    internal static readonly SettingsItem[] All =
    [
        new("settings", SettingsKind.WindowsSettings, "ms-settings:", "IconSettings", "settings|ayarlar|الإعدادات|options"),
        new("system_about", SettingsKind.WindowsSettings, "ms-settings:about", "IconCpu", "about|pc name|specs|device name|version|build|hakkında|معلومات الجهاز|اسم الجهاز"),
        new("display", SettingsKind.WindowsSettings, "ms-settings:display", "IconMonitor", "display|screen|monitor|resolution|scale|refresh rate|ekran ayarları|الدقة|شاشة|display settings"),
        new("sound", SettingsKind.WindowsSettings, "ms-settings:sound", "IconVolume", "audio|volume|speakers|microphone|output|input|ses ayarları|السماعات|الميكروفون|sound settings"),
        new("volume_mixer", SettingsKind.WindowsSettings, "ms-settings:apps-volumemixer", "IconMixer", "app volume|per app|ses düzeyi|مستوى الصوت", 22000),
        new("notifications", SettingsKind.WindowsSettings, "ms-settings:notifications", "IconBell", "notification settings|bildirim ayarları|alerts|تنبيهات"),
        new("power_sleep", SettingsKind.WindowsSettings, "ms-settings:powersleep", "IconBattery", "power|battery|sleep|screen off|güç|pil|uyku|البطارية|الطاقة"),
        new("storage", SettingsKind.WindowsSettings, "ms-settings:storagesense", "IconHardDrive", "disk space|storage sense|clean up|depolama alanı|مساحة القرص"),
        new("multitasking", SettingsKind.WindowsSettings, "ms-settings:multitasking", "IconLayout", "snap windows|virtual desktops|snap|çoklu görev"),
        new("clipboard", SettingsKind.WindowsSettings, "ms-settings:clipboard", "IconClipboard", "clipboard history|pano geçmişi|سجل الحافظة"),
        new("remote_desktop", SettingsKind.WindowsSettings, "ms-settings:remotedesktop", "IconMonitor", "rdp|remote|uzak masaüstü"),
        new("bluetooth", SettingsKind.WindowsSettings, "ms-settings:bluetooth", "IconBluetooth", "bluetooth settings|pair device|devices|أجهزة|بلوتوث"),
        new("printers", SettingsKind.WindowsSettings, "ms-settings:printers", "IconFile", "printer|scanner|yazıcı|tarayıcı|طابعة"),
        new("mouse", SettingsKind.WindowsSettings, "ms-settings:mousetouchpad", "IconMouse", "pointer|cursor|scroll|fare|imleç|الفأرة|المؤشر"),
        new("touchpad", SettingsKind.WindowsSettings, "ms-settings:devices-touchpad", "IconMouse", "gestures|trackpad|dokunmatik|لمس"),
        new("typing", SettingsKind.WindowsSettings, "ms-settings:typing", "IconKeyboard", "autocorrect|spelling|keyboard settings|yazım|الإملاء"),
        new("autoplay", SettingsKind.WindowsSettings, "ms-settings:autoplay", "IconUsbEject", "removable drives|memory card|otomatik oynat"),
        new("usb", SettingsKind.WindowsSettings, "ms-settings:usb", "IconUsbEject", "usb devices|usb settings"),
        new("network", SettingsKind.WindowsSettings, "ms-settings:network-status", "IconWifi", "network settings|internet|connection|ağ ayarları|الشبكة|الاتصال|network"),
        new("wifi", SettingsKind.WindowsSettings, "ms-settings:network-wifi", "IconWifi", "wifi|wireless|kablosuz|لاسلكي|wi-fi settings"),
        new("ethernet", SettingsKind.WindowsSettings, "ms-settings:network-ethernet", "IconGlobe", "lan|cable|wired|kablolu|سلكي"),
        new("vpn", SettingsKind.WindowsSettings, "ms-settings:network-vpn", "IconLock", "virtual private network|vpn settings"),
        new("airplane", SettingsKind.WindowsSettings, "ms-settings:network-airplanemode", "IconGlobe", "flight mode|uçak|الطيران"),
        new("hotspot", SettingsKind.WindowsSettings, "ms-settings:network-mobilehotspot", "IconWifi", "hotspot|tethering|share internet|نقطة اتصال"),
        new("proxy", SettingsKind.WindowsSettings, "ms-settings:network-proxy", "IconGlobe", "proxy server|vekil|بروكسي"),
        new("data_usage", SettingsKind.WindowsSettings, "ms-settings:datausage", "IconActivity", "data limit|metered|veri|البيانات"),
        new("personalization", SettingsKind.WindowsSettings, "ms-settings:personalization", "IconSparkle", "customize|appearance|kişiselleştir|تخصيص"),
        new("background", SettingsKind.WindowsSettings, "ms-settings:personalization-background", "IconSparkle", "wallpaper|desktop background|duvar kâğıdı|خلفية سطح المكتب"),
        new("colors", SettingsKind.WindowsSettings, "ms-settings:personalization-colors", "IconPipette", "accent color|dark mode|light mode|transparency|vurgu rengi|الوضع الداكن|لون التمييز"),
        new("themes", SettingsKind.WindowsSettings, "ms-settings:themes", "IconSparkle", "theme|tema|ثيم"),
        new("lockscreen", SettingsKind.WindowsSettings, "ms-settings:lockscreen", "IconLock", "lock screen|kilit|قفل"),
        new("taskbar", SettingsKind.WindowsSettings, "ms-settings:taskbar", "IconDock", "taskbar settings|görev çubuğu"),
        new("start_settings", SettingsKind.WindowsSettings, "ms-settings:personalization-start", "IconApps", "start menu|pinned|başlat menüsü|قائمة ابدأ"),
        new("fonts", SettingsKind.WindowsSettings, "ms-settings:fonts", "IconEdit", "typeface|font|yazı tipi|خط"),
        new("apps", SettingsKind.WindowsSettings, "ms-settings:appsfeatures", "IconApps", "apps and features|uninstall|programs|kaldır|إلغاء التثبيت|البرامج"),
        new("default_apps", SettingsKind.WindowsSettings, "ms-settings:defaultapps", "IconOpen", "default browser|file association|varsayılan|المتصفح الافتراضي"),
        new("optional_features", SettingsKind.WindowsSettings, "ms-settings:optionalfeatures", "IconTools", "windows features|isteğe bağlı"),
        new("startup_apps", SettingsKind.WindowsSettings, "ms-settings:startupapps", "IconBolt", "autostart|run at startup|başlangıç|بدء التشغيل"),
        new("accounts", SettingsKind.WindowsSettings, "ms-settings:yourinfo", "IconPerson", "profile|user|account|hesap|ملفك الشخصي|المستخدم"),
        new("signin", SettingsKind.WindowsSettings, "ms-settings:signinoptions", "IconLock", "password|pin|windows hello|fingerprint|şifre|كلمة المرور|بصمة"),
        new("email_accounts", SettingsKind.WindowsSettings, "ms-settings:emailandaccounts", "IconInbox", "mail|e-posta|البريد الإلكتروني"),
        new("datetime", SettingsKind.WindowsSettings, "ms-settings:dateandtime", "IconCalendar", "clock|time zone|zaman dilimi|saat|المنطقة الزمنية"),
        new("region", SettingsKind.WindowsSettings, "ms-settings:regionformatting", "IconGlobe", "regional format|country|bölge|region format|التنسيق الإقليمي"),
        new("language", SettingsKind.WindowsSettings, "ms-settings:regionlanguage", "IconGlobe", "display language|keyboard layout|input language|dil|لغة العرض|تخطيط لوحة المفاتيح"),
        new("speech", SettingsKind.WindowsSettings, "ms-settings:speech", "IconMic", "voice|text to speech|ses tanıma|الصوت"),
        new("game_bar", SettingsKind.WindowsSettings, "ms-settings:gaming-gamebar", "IconSmile", "xbox|game bar|capture|oyun"),
        new("game_mode", SettingsKind.WindowsSettings, "ms-settings:gaming-gamemode", "IconSmile", "gaming|performance|oyun"),
        new("accessibility", SettingsKind.WindowsSettings, "ms-settings:easeofaccess", "IconEye", "ease of access|erişim kolaylığı|سهولة الوصول"),
        new("text_size", SettingsKind.WindowsSettings, "ms-settings:easeofaccess-display", "IconEye", "make text bigger|font size|yazı boyutu|تكبير النص"),
        new("narrator", SettingsKind.WindowsSettings, "ms-settings:easeofaccess-narrator", "IconHeadphones", "screen reader|ekran okuyucu|قارئ الشاشة"),
        new("magnifier", SettingsKind.WindowsSettings, "ms-settings:easeofaccess-magnifier", "IconSearch", "zoom screen|büyüteç|تكبير الشاشة"),
        new("high_contrast", SettingsKind.WindowsSettings, "ms-settings:easeofaccess-highcontrast", "IconMoon", "high contrast|yüksek karşıtlık|تباين عالٍ"),
        new("privacy", SettingsKind.WindowsSettings, "ms-settings:privacy", "IconLock", "privacy settings|permissions|gizlilik|الخصوصية"),
        new("location", SettingsKind.WindowsSettings, "ms-settings:privacy-location", "IconMapPin", "location services|konum|الموقع"),
        new("camera_privacy", SettingsKind.WindowsSettings, "ms-settings:privacy-webcam", "IconCamera", "webcam|camera access|kamera|الكاميرا"),
        new("mic_privacy", SettingsKind.WindowsSettings, "ms-settings:privacy-microphone", "IconMic", "microphone access|mikrofon|الميكروفون"),
        new("update", SettingsKind.WindowsSettings, "ms-settings:windowsupdate", "IconRefresh", "updates|check for updates|güncelleme|تحديث|التحديثات"),
        new("update_history", SettingsKind.WindowsSettings, "ms-settings:windowsupdate-history", "IconRefresh", "installed updates|geçmiş|updates history"),
        new("security", SettingsKind.WindowsSettings, "ms-settings:windowsdefender", "IconLock", "defender|antivirus|virus|firewall|güvenlik|الحماية|مكافحة الفيروسات"),
        new("backup", SettingsKind.WindowsSettings, "ms-settings:backup", "IconArchive", "backup settings|yedek|احتياطي"),
        new("recovery", SettingsKind.WindowsSettings, "ms-settings:recovery", "IconRotate", "reset this pc|reset pc|advanced startup|sıfırla|إعادة تعيين|استعادة"),
        new("activation", SettingsKind.WindowsSettings, "ms-settings:activation", "IconCheck", "product key|license|etkinleştir|مفتاح المنتج|تفعيل"),
        new("troubleshoot", SettingsKind.WindowsSettings, "ms-settings:troubleshoot", "IconTools", "fix problems|troubleshooter|sorun giderme|إصلاح"),
        new("developers", SettingsKind.WindowsSettings, "ms-settings:developers", "IconTerminal", "developer mode|dev mode|geliştirici|وضع المطور"),
        new("find_device", SettingsKind.WindowsSettings, "ms-settings:findmydevice", "IconMapPin", "locate device|cihazımı bul"),
        new("night_light", SettingsKind.WindowsSettings, "ms-settings:nightlight", "IconMoon", "blue light|warm screen|gece|الضوء الأزرق"),
        new("text_input", SettingsKind.WindowsSettings, "ms-settings:personalization-textinput", "IconKeyboard", "touch keyboard|emoji|ime|dokunmatik klavye", 22000),
        new("control_panel", SettingsKind.ControlPanel, "control.exe", "IconSettings", "control|classic settings|denetim|لوحة التحكم"),
        new("programs", SettingsKind.ControlPanel, "appwiz.cpl", "IconApps", "uninstall|appwiz|add remove programs|program kaldır|إلغاء تثبيت برنامج"),
        new("power_options", SettingsKind.ControlPanel, "powercfg.cpl", "IconBattery", "power plan|sleep|hibernate|lid|güç planı|خطة الطاقة"),
        new("mouse_cpl", SettingsKind.ControlPanel, "main.cpl", "IconMouse", "classic mouse|pointer speed|double click|buttons|fare|الفأرة"),
        new("sound_cpl", SettingsKind.ControlPanel, "mmsys.cpl", "IconVolume", "playback devices|recording devices|mmsys|ses aygıtları|أجهزة التشغيل"),
        new("datetime_cpl", SettingsKind.ControlPanel, "timedate.cpl", "IconCalendar", "timedate|internet time|clock classic"),
        new("region_cpl", SettingsKind.ControlPanel, "intl.cpl", "IconGlobe", "intl|date format|number format|regional settings|bölge ayarları"),
        new("internet_options", SettingsKind.ControlPanel, "inetcpl.cpl", "IconGlobe", "inetcpl|internet properties|browser settings|certificates"),
        new("network_connections", SettingsKind.ControlPanel, "ncpa.cpl", "IconWifi", "ncpa|adapters|network adapter|ağ bağdaştırıcıları|محولات الشبكة"),
        new("system_properties", SettingsKind.ControlPanel, "sysdm.cpl", "IconCpu", "sysdm|computer name|performance options|system protection|sistem özellikleri"),
        new("environment_variables", SettingsKind.ControlPanel, "SystemPropertiesAdvanced.exe", "IconTerminal", "env|path variable|advanced system properties|ortam|PATH"),
        new("firewall", SettingsKind.ControlPanel, "firewall.cpl", "IconLock", "firewall|güvenlik duvarı|الجدار الناري"),
        new("user_accounts", SettingsKind.ControlPanel, "netplwiz.exe", "IconPerson", "netplwiz|auto login|autologon|kullanıcı hesapları|تسجيل دخول تلقائي"),
        new("optional_features_cp", SettingsKind.ControlPanel, "OptionalFeatures.exe", "IconTools", "turn windows features on or off|hyper-v|wsl|windows özelliklerini aç veya kapat"),
        new("color_management", SettingsKind.ControlPanel, "colorcpl.exe", "IconPipette", "icc profile|display color|renk profili"),
        new("device_manager", SettingsKind.Tool, "devmgmt.msc", "IconMonitor", "devmgmt.msc|hardware|drivers|sürücüler|التعريفات"),
        new("task_manager", SettingsKind.Tool, "taskmgr.exe", "IconActivity", "taskmgr.exe|processes|işlemler|العمليات"),
        new("services", SettingsKind.Tool, "services.msc", "IconTools", "services.msc|background services|hizmet"),
        new("event_viewer", SettingsKind.Tool, "eventvwr.msc", "IconListCheck", "eventvwr|logs|olay günlüğü|سجل الأحداث"),
        new("disk_management", SettingsKind.Tool, "diskmgmt.msc", "IconHardDrive", "diskmgmt|partition|format drive|disk bölümü|تقسيم القرص"),
        new("computer_management", SettingsKind.Tool, "compmgmt.msc", "IconCpu", "compmgmt|admin tools|yönetim"),
        new("task_scheduler", SettingsKind.Tool, "taskschd.msc", "IconTimer", "taskschd|scheduled tasks|zamanlanmış görevler"),
        new("group_policy", SettingsKind.Tool, "gpedit.msc", "IconSettings", "gpedit|group policy|grup ilkesi"),
        new("registry_editor", SettingsKind.Tool, "regedit.exe", "IconTerminal", "regedit|registry|kayıt defteri|السجل"),
        new("resource_monitor", SettingsKind.Tool, "resmon.exe", "IconGauge", "resmon|cpu usage|disk usage|kaynak"),
        new("performance_monitor", SettingsKind.Tool, "perfmon.exe", "IconGauge", "perfmon|counters|performans"),
        new("system_information", SettingsKind.Tool, "msinfo32.exe", "IconCpu", "msinfo32|hardware info|sistem bilgisi"),
        new("disk_cleanup", SettingsKind.Tool, "cleanmgr.exe", "IconTrash", "cleanmgr|temporary files|geçici dosyalar|ملفات مؤقتة"),
        new("memory_diagnostic", SettingsKind.Tool, "mdsched.exe", "IconMemory", "mdsched|ram test|memory test|bellek"),
        new("remote_connection", SettingsKind.Tool, "mstsc.exe", "IconMonitor", "mstsc|rdp client|uzak bağlantı"),
        new("character_map", SettingsKind.Tool, "charmap.exe", "IconEdit", "charmap|symbols|special characters|özel karakterler"),
    ];

    internal static IEnumerable<SettingsItem> Available() => Available(Environment.OSVersion.Version.Build, path => System.IO.File.Exists(path));

    /// <summary>The items that exist on a Windows build; <paramref name="toolExists"/> says whether a tool file is there.</summary>
    internal static IEnumerable<SettingsItem> Available(int build, Func<string, bool> toolExists) => All.Where(item =>
        build >= item.MinBuild && (item.File.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) || item.File.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || toolExists(item.Target)));

    internal static bool IsKnownTarget(string? target) =>
        !string.IsNullOrWhiteSpace(target) && All.Any(item => item.Target.Equals(target, StringComparison.OrdinalIgnoreCase));

    /// <summary>The words the user sees next to a result: "Settings", "Control Panel" or "Windows tool".</summary>
    internal static string KindLabel(SettingsKind kind) => kind switch
    {
        SettingsKind.WindowsSettings => UiText.Get("Settings"),
        SettingsKind.ControlPanel => UiText.Get("StartControlPanel"),
        SettingsKind.Command => UiText.Get("SysCmdKind"),
        SettingsKind.Workspace => UiText.Get("Workspaces"),
        SettingsKind.Plugin => UiText.Get("PluginKind"),
        SettingsKind.Dockhaven => UiText.Get("SettingsKindDockhaven"),
        _ => UiText.Get("SettingsKindTool")
    };

    /// <summary>
    /// Matches a query against names and aliases. Arabic letters are normalised the same way as in the Start menu search,
    /// so alef variants, diacritics and Arabic-Indic digits do not matter. Lower rank is a better match.
    /// </summary>
    internal static IEnumerable<(SettingsItem Item, string Title, int Rank)> Find(string query, CompareInfo compare, IEnumerable<SettingsItem>? items = null)
    {
        if (query.Length < 2 || !query.Any(char.IsLetterOrDigit)) yield break;
        foreach (var item in items ?? Available())
        {
            var title = item.Name;
            var rank = RankName(title, item.Aliases, query, compare);
            if (rank != int.MaxValue) yield return (item, title, rank);
        }
    }

    /// <summary>The rank of a name and its '|'-separated aliases for a query (lower is better; int.MaxValue: no match). Arabic is normalised.</summary>
    internal static int RankName(string name, string aliases, string query, CompareInfo compare)
    {
        var wanted = StartMenuWindow.SearchForm(query);
        var rank = Rank(StartMenuWindow.SearchForm(name), wanted, compare);
        foreach (var alias in aliases.Split('|'))
        {
            var form = StartMenuWindow.SearchForm(alias);
            var aliasRank = Math.Min(Rank(form, wanted, compare), Rank(form, wanted, CultureInfo.InvariantCulture.CompareInfo));
            if (aliasRank != int.MaxValue) rank = Math.Min(rank, aliasRank + 1);
        }
        return rank;
    }

    private static int Rank(string name, string query, CompareInfo compare)
    {
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return compare.IndexOf(name, query, options) switch
        {
            < 0 => int.MaxValue,
            0 when compare.Compare(name, query, options) == 0 => 0,
            0 => 2,
            _ => 4
        };
    }
}
