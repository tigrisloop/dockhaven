using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Dockhaven's own list of file names: it runs only while its switch is on. The self-check never reads this PC's files.</summary>
public partial class App
{
    private void StartFileNameIndex()
    {
        if (Smoke) return;
        FeaturePreferences.Changed += (_, _) => FileNameIndex.Shared.Follow(FeaturePreferences.Current.FileSearch);
        FileNameIndex.Shared.Follow(FeaturePreferences.Current.FileSearch);
    }
}
