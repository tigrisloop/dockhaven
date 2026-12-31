using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven;

public partial class App
{
    /// <summary>
    /// Shows the tour or What's new when it is due: 40 seconds after the start, which is past the Ramadan question, then every 30 seconds
    /// while the PC is locked, a full-screen app is in front or a question is open. No timer when nothing is due.
    /// </summary>
    private void StartWhatsNew()
    {
        if (WhatsNew.Check(DataDirectory) == WhatsNew.Page.None) return;
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(40) };
        timer.Tick += (_, _) =>
        {
            timer.Interval = TimeSpan.FromSeconds(30);
            if (_exiting || WhatsNew.Offer(() => WhatsNew.Check(DataDirectory),
                    () => SessionPause.Paused || FullScreen.AppInFront() || Windows.OfType<GlassDialog>().Any(question => question.IsVisible)
                        || Windows.OfType<WelcomeWindow>().Any(open => open.IsVisible),
                    page => ShowWhatsNew(page, byItself: true)))
                timer.Stop();
        };
        timer.Start();
    }

    /// <summary>Opens the tour or What's new (one at a time); <paramref name="byItself"/> when nobody asked for it.</summary>
    internal void ShowWhatsNew(WhatsNew.Page page, bool byItself = false)
    {
        foreach (var open in Windows.OfType<WelcomeWindow>().Where(window => window.IsVisible).ToArray())
        {
            if (open is TourWindow != (page == WhatsNew.Page.Tour)) { open.Close(); continue; }
            open.WindowState = System.Windows.WindowState.Normal;
            open.Activate();
            return;
        }
        WhatsNew.Open(DataDirectory, page, typeof(App).Assembly.GetName().Version!, byItself, () =>
        {
            WelcomeWindow next = page == WhatsNew.Page.Tour ? new TourWindow(ShowSettings) : new WhatsNewWindow(ShowSettings);
            next.Show();
        });
    }
}
