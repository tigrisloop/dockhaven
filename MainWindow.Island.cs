namespace Dockhaven;

public partial class MainWindow
{
    private IslandWindow? _island;

    /// <summary>Shows or hides the top-centre island to match the setting.</summary>
    private void ApplyIsland()
    {
        var on = _preferences.Current.Island && !((App)System.Windows.Application.Current).Smoke;
        if (on && _island is null)
        {
            _island = new IslandWindow();
            _island.Show();
            _island.SetSuppressed(_ownFullScreenHide || _replacementSession?.FullScreenSuppressed == true);
        }
        else if (!on && _island is not null)
        {
            _island.Close();
            _island = null;
        }
        _island?.ApplyActivities(_preferences.Current.LiveActivities ?? new());
        _island?.Visualize();
    }

    /// <summary>I on the dock keyboard: on to the island and its cards, when it is there.</summary>
    private bool KeyboardToIsland()
    {
        if (_island is not { IsVisible: true } island) return false;
        var back = _foregroundBeforeKeys;
        EndDockKeyboard(restore: false);
        return island.TakeKeyboard(back);
    }
}
