using System.Globalization;
using System.IO;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Quick Search's rows of screenshot history.</summary>
public sealed partial class QuickSearchWindow
{
    /// <summary>A kept capture: shown in the preview first, as any file; Ctrl+Enter and "Open" go to its app.</summary>
    private Row CaptureRow(CaptureResult capture)
    {
        void InApp()
        {
            Dismiss();
            if (FileSource.Opens(capture.Path) is { } target) _launch(target);
            Remember();
        }
        (string Name, Action Run) location = (UiText.Get("AppGridShowLocation"), () =>
        {
            if (FileSource.Folder(Path.GetDirectoryName(capture.Path)) is { } folder) _launch(folder);
        });
        return new(capture.Id, capture.Title, UiText.Format("CaptureHistoryRow", capture.Taken.ToString("g", CultureInfo.CurrentCulture)),
            () => FilePicture(capture.Path, false), () =>
            {
                Dismiss();
                _preview(capture.Path);
                Remember();
            }, (UiText.Get("OpenItem"), InApp), location)
        { InApp = InApp };
    }
}
