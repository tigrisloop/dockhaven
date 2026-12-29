using System.Windows.Controls;
using System.Windows.Media;
using Xunit;
using static Dockhaven.Tests.CaptureMarksTests;

namespace Dockhaven.Tests;

/// <summary>The scroll area of a tall capture. No window is shown and nothing of the screen is captured.</summary>
[Collection("UiText")]
public class ScrollEditorTests
{
    [Fact]
    public void TheScrollAreaIsNotASecondTabStopInsideThePicture() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        using var sent = new Sent();
        var editor = new CaptureEditorWindow(Picture(160, 2200, (_, _) => Colors.White), () => true, sent.To, scrolling: true);
        try { Assert.False(Assert.IsType<ScrollViewer>(editor.Surface.Content).Focusable); }
        finally { editor.Close(); }
    });
}
