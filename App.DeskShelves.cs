using Dockhaven.DesktopWidgets;

namespace Dockhaven;

public partial class App
{
    internal DeskShelfHost? DeskShelves { get; private set; }

    /// <summary>"Desktop shelves", with both docks: while it is off nothing is read, watched or shown.</summary>
    private void StartDeskShelves()
    {
        DeskShelves = new DeskShelfHost();
        void Apply() => DeskShelves.Apply(FeaturePreferences.Current.DeskShelves);
        FeaturePreferences.Changed += (_, _) => Apply();
        // After the dock is up, so the shelves never delay it.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, Apply);
    }
}
