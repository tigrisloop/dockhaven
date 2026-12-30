using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// Short messages while the full dock is not there (the compact dock): a small pill of the app's own, made for a message and closed
/// after it. The full dock takes the messages itself when it opens. The "cards from the dock" setting is about the full dock only.
/// </summary>
public partial class App
{
    internal VolumeHud? MessagePill { get; private set; }
    /// <summary>Is a full-screen app in front? The one question for both docks; a test puts its own answer here.</summary>
    internal Func<bool> FullScreenAppInFront = Services.FullScreen.AppInFront;
    /// <summary>A test cloaks the pill before it is shown.</summary>
    internal Action<VolumeHud>? PillMade;

    internal void TakeMessages() => Ui.HudHandler = ShowPill;

    private void ShowPill(string iconKey, string text)
    {
        if (_exiting) return; // no new window on the way out
        if (MessagePill is null)
        {
            MessagePill = new VolumeHud { CloseWhenGone = true };
            MessagePill.Closed += (_, _) => MessagePill = null;
            PillMade?.Invoke(MessagePill);
        }
        MessagePill.ShowMessage(iconKey, text);
    }
}
