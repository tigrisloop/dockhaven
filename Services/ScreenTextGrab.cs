using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

/// <summary>
/// Copy text from anywhere on the screen: the user drags over the words (<see cref="ScreenCapture"/>) and Windows' own text
/// recognition (the same engine the clipboard "OCR" button uses) reads that part. Only the text goes to the clipboard: the
/// picture stays in memory for the few seconds the selection takes and is never saved, logged or sent anywhere.
/// </summary>
internal static class ScreenTextGrab
{
    /// <summary>Starts a selection and copies its text. <paramref name="delayMs"/> lets a window that is closing (Quick Search, Start) fade out first.</summary>
    internal static async void Start(int delayMs = 0)
    {
        var (text, error) = await ReadRegionAsync(delayMs);
        if (text is not null && !SetClipboard(text)) error = "ScreenTextFailed";
        if (error is not null) Ui.ShowHud("IconClipboard", UiText.Get(error));
        else if (text is not null) Ui.ShowHud("IconCheck", UiText.Get("ScreenTextCopied"));
    }

    /// <summary>
    /// Lets the person drag over a part of the screen and reads its text; the clipboard is not touched. Both values are null when
    /// nothing was chosen or a selection is already open; an error is a UiText key.
    /// </summary>
    internal static async Task<(string? Text, string? ErrorKey)> ReadRegionAsync(int delayMs = 0)
    {
        try { return await ScreenCapture.RegionAsync(UiText.Get("ScreenTextHint"), delayMs, Read); }
        catch (Exception ex) when (ex is COMException or ExternalException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            AppLog.Write($"Screen text: {ex.GetType().Name}: {ex.Message}");
            return (null, "ScreenTextFailed");
        }
    }

    // ---- reading it ----

    private static async Task<(string? Text, string? ErrorKey)> Read(BitmapSource image)
    {
        var languages = Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages;
        var tag = PickLanguage(languages.Select(l => l.LanguageTag).ToArray(), UiText.ContentLanguage.IetfLanguageTag,
            Windows.System.UserProfile.GlobalizationPreferences.Languages.ToArray());
        if (tag is null) return (null, "ScreenTextNoLanguage");
        var language = languages.First(l => l.LanguageTag == tag);
        // Small selections read better when enlarged.
        if (Math.Min(image.PixelWidth, image.PixelHeight) < 100)
        {
            var scale = Math.Min(3.0, 100.0 / Math.Min(image.PixelWidth, image.PixelHeight));
            var bigger = new TransformedBitmap(image, new ScaleTransform(scale, scale));
            bigger.Freeze();
            image = bigger;
        }
        var text = (await ClipboardOcr.Read(image, language)).Trim();
        return text.Length == 0 ? (null, "ScreenTextNone") : (text, null);
    }

    /// <summary>The recognizer to use: the interface language if Windows has it, else the first of the user's languages that has one, else any.</summary>
    internal static string? PickLanguage(IReadOnlyList<string> available, string interfaceTag, IReadOnlyList<string> userLanguages)
    {
        if (available.Count == 0) return null;
        static string Base(string tag) => tag.Split('-')[0];
        string? Match(string wanted) =>
            available.FirstOrDefault(a => string.Equals(a, wanted, StringComparison.OrdinalIgnoreCase))
            ?? available.FirstOrDefault(a => string.Equals(Base(a), Base(wanted), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(interfaceTag) && Match(interfaceTag) is { } own) return own;
        foreach (var language in userLanguages)
            if (Match(language) is { } found) return found;
        return available[0];
    }

    private static bool SetClipboard(string text)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try { Clipboard.SetText(text); return true; }
            catch (COMException) { System.Threading.Thread.Sleep(60); }
        }
        return false;
    }
}
