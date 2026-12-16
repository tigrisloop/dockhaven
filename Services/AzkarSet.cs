namespace Dockhaven.Services;

public enum AzkarPeriod { Morning, Evening }

/// <summary>Which azkar set is due: morning from Fajr until Asr, evening from Asr until the next Fajr. Pure, so it can be tested.</summary>
public static class AzkarSet
{
    /// <summary>Fallback when the prayer times are not known yet (no network, no city): 05:00 and 15:30.</summary>
    public static readonly TimeSpan DefaultFajr = TimeSpan.FromHours(5), DefaultAsr = TimeSpan.FromHours(15.5);

    public static AzkarPeriod For(TimeSpan timeOfDay, TimeSpan? fajr, TimeSpan? asr)
    {
        var start = fajr ?? DefaultFajr;
        var end = asr ?? DefaultAsr;
        return timeOfDay >= start && timeOfDay < end ? AzkarPeriod.Morning : AzkarPeriod.Evening;
    }

    /// <summary>The entries for a period: morning and evening both read the azkar verses; the verse list is for the verse of the moment.</summary>
    public static IReadOnlyList<AzkarTexts.Entry> Entries(bool azkar) => AzkarTexts.All.Where(e => e.IsAzkar == azkar).ToList();

    /// <summary>The Quran azkar (Ayat al-Kursi and the last three surahs). Quran text only: no other azkar or hadith are bundled.</summary>
    public static IReadOnlyList<AzkarTexts.Entry> ForPeriod(AzkarPeriod period) => Entries(true);

    /// <summary>The entry after <paramref name="index"/> (wraps). Index outside the list starts at 0.</summary>
    public static int Next(int index, int count) => count <= 0 ? 0 : (index < 0 || index >= count ? 0 : (index + 1) % count);
}
