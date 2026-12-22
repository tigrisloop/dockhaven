using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.DesktopWidgets;
using Dockhaven.DesktopWidgets.Kinds;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The desktop music widget and the recent songs. The hub is set by hand: no real player is asked.</summary>
public class MusicWidgetRecentTests
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

    private sealed class Host : IDeskHost
    {
        public DeskItem Item { get; } = new() { Kind = "music", Size = DeskSize.Medium };
        public bool IsLive => true;
        public void Save() { }
        public void Rebuild() { }
        public void FocusInput(IInputElement element) { }
    }

    private static void Song(string title, bool playing)
    {
        typeof(MediaHub).GetProperty("Title")!.SetValue(MediaHub.Instance, title);
        typeof(MediaHub).GetProperty("Playing")!.SetValue(MediaHub.Instance, playing);
    }

    private static void Report() => typeof(HubBase).GetMethod("Raise", Hidden)!.Invoke(MediaHub.Instance, null);

    private static int Rows(DependencyObject root) =>
        (root is ScrollViewer { Content: StackPanel list } ? list.Children.Count : 0)
        + LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().Sum(Rows);

    [Fact]
    public void OnlyThePlayersReportCountsAsPlayingAndACoveredWidgetCatchesUp() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var listeners = typeof(HubBase).GetField("_listeners", Hidden)!;
        var store = RecentSongs.Shared;
        store.Clear();
        listeners.SetValue(MediaHub.Instance, (int)listeners.GetValue(MediaHub.Instance)! + 1); // never the first listener: Windows' players are not opened
        using var widget = new MusicWidget { Host = new Host() };
        try
        {
            Song("left over", playing: true);
            var root = widget.Build();
            widget.Attach();
            store.Idle.Wait();
            Assert.Empty(store.All()); // drawn again, not played again
            Report();
            store.Idle.Wait();
            Assert.Equal("left over", Assert.Single(store.All()).Title);

            Song("", playing: false);
            Report();
            Assert.Equal(1, Rows(root));
            widget.Detach();
            store.Remember("while covered", "", "", "Spotify", 1, null);
            widget.Attach();
            Assert.Equal(2, Rows(root));
        }
        finally
        {
            Song("", playing: false);
            widget.Detach();
            listeners.SetValue(MediaHub.Instance, (int)listeners.GetValue(MediaHub.Instance)! - 1);
            store.Clear();
        }
    });

    [Fact]
    public void ALongListIsFilledInSteps() => Sta.Run(() =>
    {
        var songs = Enumerable.Range(0, 70).Select(i => new RecentSongs.Song("s" + i, "", "", "", 0, 0)).ToArray();
        var list = new StackPanel();
        var more = RecentSongs.FillInSteps(list, songs, s => new TextBlock { Text = s.Title });
        Assert.Equal(30, list.Children.Count);
        for (var i = 0; i < 4; i++) more();
        Assert.Equal(songs.Select(s => s.Title), list.Children.Cast<TextBlock>().Select(t => t.Text));
    });
}
