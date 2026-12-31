using Dockhaven.Services;

namespace Dockhaven;

public partial class App
{
    internal AutomationHost? AutomationRunner { get; private set; }

    /// <summary>Automations cost nothing while no rule is switched on. A checks run never acts by itself.</summary>
    private void StartAutomations(ApplicationPreferences preferences)
    {
        if (Smoke || AutomationRunner is not null) return;
        var runner = AutomationRunner = new AutomationHost(new WindowsAutomationPlatform(this, preferences));
        preferences.Changed += (_, _) => runner.Sync();
        Exit += (_, _) => runner.Dispose();
    }
}
