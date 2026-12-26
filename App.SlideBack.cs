using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Keep windows inside the screen: listening only while the switch is on.</summary>
public partial class App
{
    private WindowSlideBack? _slideBack;

    private void StartSlideBack()
    {
        if (Smoke) return; // the self-test places windows where it likes
        FeaturePreferences.Changed += (_, _) => SyncSlideBack();
        Exit += (_, _) => _slideBack?.Stop();
        SyncSlideBack();
    }

    private void SyncSlideBack()
    {
        if (FeaturePreferences.Current.SlideBack?.Enabled != true) _slideBack?.Stop();
        else (_slideBack ??= WindowSlideBack.ForWindows()).Start();
    }
}
