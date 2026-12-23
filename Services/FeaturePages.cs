using System.Globalization;
using System.Reflection;

namespace Dockhaven.Services;

/// <summary>
/// One feature's place in Settings: the tab it sits on and the words Quick Search finds it by. Its title is the UiText key "SetPage_" + Id.
/// A feature fills its place with one method in its own file, <c>private void Build{Id}Panel(StackPanel panel)</c> in SettingsWindow.{Id}.cs.
/// Until that method exists the place is hidden and Quick Search does not offer it.
/// </summary>
internal sealed record FeaturePage(string Id, string Tab, string Aliases)
{
    internal const string TargetPrefix = "dockhaven-settings:";

    internal string Title => UiText.Get("SetPage_" + Id);
    internal string Target => TargetPrefix + Id;

    internal MethodInfo? Builder => typeof(SettingsWindow).GetMethod($"Build{Id}Panel", BindingFlags.Instance | BindingFlags.NonPublic);
}

/// <summary>Every feature place in Settings, in the order they stand on their tab.</summary>
internal static class FeaturePages
{
    internal static readonly FeaturePage[] All =
    [
        new("Hotkeys", "Keyboard", "hotkey|key combination|kısayol tuşu|اختصار لوحة المفاتيح"),
        new("ShortcutSheet", "Keyboard", "cheat sheet|hold key|tuş listesi|قائمة الاختصارات"),
        new("NumberKeys", "Keyboard", "win+1|win number|sayı tuşu|أرقام"),
        new("Mars", "Mars", "ai|assistant|translate|rewrite|yapay zekâ|çeviri|ذكاء اصطناعي|ترجمة"),
        new("WindowCommands", "Windows", "half screen|thirds|centre window|yarım ekran|نصف الشاشة"),
        new("DesktopReveal", "Windows", "show desktop|wallpaper click|masaüstünü göster|إظهار سطح المكتب"),
        new("SlideBack", "Windows", "off screen|slide back|ekran dışı|خارج الشاشة"),
        new("AppNap", "Windows", "efficiency mode|app nap|battery|verimlilik modu|وضع الكفاءة"),
        new("Tiling", "Windows", "tile windows|layout|columns|pencere düzeni|تجانب"),
        new("DisplayRestore", "Windows", "monitor|undock|restore windows|monitör|شاشة خارجية"),
        new("WindowTabs", "Windows", "group windows|tabs|pencere grubu|تجميع النوافذ"),
        new("Pip", "Windows", "pip|always on top|thumbnail|küçük pencere|نافذة صغيرة"),
        new("WindowRules", "Windows", "opacity|transparent window|start position|saydamlık|شفافية النافذة"),
        new("FileSearch", "Tools", "find files|everything|index|dosya bul|فهرس الملفات"),
        new("Snippets", "Tools", "text expander|abbreviation|kısaltma|اختصار نص"),
        new("QuickSearchShelf", "Tools", "recent searches|pinned results|arama geçmişi|سجل البحث"),
        new("UsageRanking", "Tools", "most used|usage|sık kullanılan|الأكثر استخدامًا"),
        new("MouseTools", "Tools", "find pointer|shake|click highlight|imleci bul|إيجاد المؤشر"),
        new("QuickLook", "Tools", "quick look|peek|preview|önizleme|معاينة سريعة"),
        new("Capture", "Tools", "screenshot|annotate|ekran görüntüsü|لقطة شاشة"),
        new("Recording", "Tools", "record screen|video|gif|ekranı kaydet|تسجيل فيديو"),
        new("CaptureHistory", "Tools", "find text in screenshots|ocr|görüntüde metin|نص داخل الصور"),
        new("Presenter", "Tools", "zoom|draw on screen|spotlight|break timer|ekrana çiz|الرسم على الشاشة"),
        new("AppUpdates", "Tools", "winget|update apps|uygulama güncelle|تحديث البرامج"),
        new("Automations", "Tools", "trigger|rule|when|tetikleyici|قاعدة تلقائية"),
        new("ScreenTime", "Tools", "app usage|daily limit|günlük sınır|حد يومي"),
        new("DeskShelves", "Tools", "fences|desktop icons|masaüstü simgeleri|أيقونات سطح المكتب"),
        new("ScreenCorners", "Appearance", "round corners|köşe|زوايا"),
        new("AttentionBounce", "Appearance", "flash|attention|dikkat|تنبيه التطبيق"),
        new("PanelMode", "Appearance", "taskbar style|full width|tam genişlik|عرض كامل"),
        new("Holidays", "Widgets", "calendar|holiday|tatil|عطلة"),
        new("Units", "Widgets", "fahrenheit|celsius|derece|فهرنهايت|مئوية"),
        new("Calls", "Widgets", "mute|meeting|sessize al|كتم الميكروفون"),
        new("Visualizer", "Widgets", "audio bars|sound|ses çubukları|أشرطة الصوت"),
        new("SystemMonitor", "Widgets", "cpu|gpu|temperature|işlemci|المعالج"),
        new("LiveActivities", "Widgets", "dynamic island|island|ada|الجزيرة"),
        new("FocusGuard", "General", "block apps|focus|dikkat dağıtan|حظر التطبيقات"),
        new("SettingsSync", "General", "onedrive|nas|sync|eşitle|مزامنة"),
        new("WhatsNew", "General", "release notes|tour|yenilikler|ما الجديد"),
        new("QuickNote", "DockExtras", "note|hot corner|not al|ملاحظة"),
        new("ThemeGallery", "DockExtras", "download themes|tema indir|تنزيل السمات"),
    ];

    internal static FeaturePage? ById(string? id) => All.FirstOrDefault(page => page.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    internal static IEnumerable<(FeaturePage Page, string Title, int Rank)> Find(string query, CompareInfo compare, Func<FeaturePage, bool>? built = null)
    {
        if (query.Length < 2 || !query.Any(char.IsLetterOrDigit)) yield break;
        foreach (var page in All)
        {
            var title = page.Title;
            var rank = SettingsCatalog.RankName(title, page.Aliases, query, compare);
            if (rank != int.MaxValue && (built ?? (p => p.Builder is not null))(page)) yield return (page, title, rank);
        }
    }
}
