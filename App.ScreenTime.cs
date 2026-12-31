using Dockhaven.Services;

namespace Dockhaven;

public partial class App
{
    private ScreenTimeHost? _screenTime;

    /// <summary>Counts up to now, before the figures are shown.</summary>
    internal void SampleScreenTime() => _screenTime?.Sample();

    /// <summary>"Screen time": the host is made only once the switch is on.</summary>
    private void StartScreenTime()
    {
        void Sync()
        {
            var on = FeaturePreferences.Current.ScreenTime?.Enabled == true;
            if (_screenTime is null && !on) return;
            (_screenTime ??= ScreenTime.ForWindows(FeaturePreferences)).Apply(on);
        }
        FeaturePreferences.Changed += (_, _) => Sync();
        Exit += (_, _) => _screenTime?.Dispose();
        SessionEnding += (_, _) => _screenTime?.Save(); // Windows may stop the process before the exit above runs
        Sync();
    }
}
