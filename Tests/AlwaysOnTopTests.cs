using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class AlwaysOnTopTests
{
    [Fact] public void ASuccessfulPinIsPinned() => Assert.Equal(AlwaysOnTop.Outcome.Pinned, AlwaysOnTop.Classify(true, 0, true, false));
    [Fact] public void ASuccessfulReleaseIsReleased() => Assert.Equal(AlwaysOnTop.Outcome.Released, AlwaysOnTop.Classify(true, 0, false, false));
    [Fact] public void AccessDeniedWithoutAdministratorMeansTheOtherAppIsElevated() => Assert.Equal(AlwaysOnTop.Outcome.NeedsAdministrator, AlwaysOnTop.Classify(false, 5, true, false));
    [Fact] public void AccessDeniedAsAdministratorIsAPlainFailure() => Assert.Equal(AlwaysOnTop.Outcome.Failed, AlwaysOnTop.Classify(false, 5, true, true));
    [Fact] public void OtherErrorsAreFailures() => Assert.Equal(AlwaysOnTop.Outcome.Failed, AlwaysOnTop.Classify(false, 1400, true, false));
    [Fact] public void NoWindowIsNeverTopmost() => Assert.False(AlwaysOnTop.IsTopmost(0));
    [Fact] public void TheDesktopTaskbarWindowIsReadWithoutError() => _ = AlwaysOnTop.IsTopmost(WindowProbe.Shell()); // any real handle must read cleanly

    [Fact]
    public void ARealWindowCanBePinnedAndReleasedAndTheStateIsReadBack()
    {
        var window = WindowProbe.Create();
        Assert.NotEqual(0, window);
        try
        {
            Assert.False(AlwaysOnTop.IsTopmost(window));
            Assert.Equal(AlwaysOnTop.Outcome.Pinned, AlwaysOnTop.Toggle(window));
            Assert.True(AlwaysOnTop.IsTopmost(window));
            Assert.Equal(AlwaysOnTop.Outcome.Released, AlwaysOnTop.Toggle(window));
            Assert.False(AlwaysOnTop.IsTopmost(window));
        }
        finally { WindowProbe.Destroy(window); }
    }

    private static class WindowProbe
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetShellWindow();
        internal static nint Shell() => GetShellWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern nint CreateWindowExW(int exStyle, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
        internal static nint Create() => CreateWindowExW(0, "STATIC", "dockhaven-test", 0x90000000, 0, 0, 10, 10, 0, 0, 0, 0);
        internal static void Destroy(nint window) => DestroyWindow(window);
    }
}
