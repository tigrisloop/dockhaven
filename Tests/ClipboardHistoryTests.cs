using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The session's list of copies. It never touches the real clipboard here: what would be written is collected.</summary>
public class ClipboardHistoryTests
{
    private readonly List<ClipboardClip> _written = [];
    private uint _sequence = 10;

    private ClipboardHistory Store(Action<ClipboardClip>? write = null) =>
        new(write ?? (clip => { _written.Add(clip); _sequence++; }), () => _sequence) { Recording = true };

    private static ClipboardClip Image(int side)
    {
        var bitmap = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, new byte[side * side * 4], side * 4);
        bitmap.Freeze();
        return new("img", bitmap);
    }

    [Fact]
    public void ARepeatedTextMovesToTheTopAndKeepsItsPin()
    {
        var store = Store();
        store.Add(new("a"));
        store.TogglePin(store.Clips[0]);
        store.Add(new("b"));
        store.Add(new("a"));
        Assert.Equal(["a", "b"], store.Clips.Select(c => c.Text));
        Assert.True(store.Clips[0].Pinned);
    }

    [Fact]
    public void ThirtyUnpinnedAreKept()
    {
        var store = Store();
        store.Add(new("keep"));
        store.TogglePin(store.Clips[0]);
        for (var i = 0; i < 40; i++) store.Add(new("t" + i));
        Assert.Equal(31, store.Clips.Count);
        Assert.Contains(store.Clips, c => c.Text == "keep");
        store.ClearUnpinned();
        Assert.Equal(["keep"], store.Clips.Select(c => c.Text));
        store.Clear();
        Assert.Empty(store.Clips);
    }

    [Fact]
    public void SixImagesAtMostAndSixPinnedOnesLeaveNoRoom()
    {
        var store = Store();
        for (var i = 0; i < 8; i++) store.Add(Image(4));
        Assert.Equal(6, store.Clips.Count);
        Assert.True(store.RoomForImage(64));
        foreach (var clip in store.Clips.ToList()) store.TogglePin(clip);
        Assert.False(store.RoomForImage(64));
        store.Remove(store.Clips[0]);
        Assert.False(store.RoomForImage(64L * 1024 * 1024)); // over the memory budget
        Assert.True(store.RoomForImage(64));
    }

    [Fact]
    public void FindFiltersByTextWithPinnedOnTop()
    {
        var store = Store();
        store.Add(new("Alpha one"));
        store.Add(new("beta"));
        store.Add(new("alpha two"));
        store.TogglePin(store.Clips[2]);
        Assert.Equal(["Alpha one", "alpha two"], store.Find(" ALPHA ").Select(c => c.Text));
        Assert.Equal(3, store.Find("").Count());
    }

    [Fact]
    public void CopyingBackMovesItUpAndRemembersItsOwnChange()
    {
        var store = Store();
        var changes = 0;
        store.Add(new("a"));
        store.Add(new("b"));
        store.Changed += () => changes++;
        Assert.True(store.Copy(store.Clips[1]));
        Assert.Equal(["a"], _written.Select(c => c.Text));
        Assert.Equal(["a", "b"], store.Clips.Select(c => c.Text));
        Assert.Equal(11u, store.OwnSequence); // the widget skips this change: it is not a new copy of the person's
        Assert.Equal(1, changes);
    }

    [Fact]
    public void AClipThatIsGoneOrNoLongerRecordedIsNotCopiedBack()
    {
        var store = Store();
        store.Add(new("a"));
        store.Add(new("b"));
        var gone = store.Clips[1];
        store.Remove(gone);
        Assert.False(store.Copy(gone));
        store.Recording = false;
        Assert.False(store.Copy(store.Clips[0]));
        Assert.Empty(_written);
        Assert.Equal(["b"], store.Clips.Select(c => c.Text));
    }

    [Fact]
    public void ABusyClipboardLeavesTheListAsItWas()
    {
        var store = Store(_ => throw new ExternalException("busy"));
        store.Add(new("a"));
        store.Add(new("b"));
        Assert.False(store.Copy(store.Clips[1]));
        Assert.Equal(["b", "a"], store.Clips.Select(c => c.Text));
    }
}
