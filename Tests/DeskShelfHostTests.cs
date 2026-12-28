using System.IO;
using System.Windows;
using Dockhaven.DesktopWidgets;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The shelves without their windows: what a drop and each menu entry do, and what they never do to a file.</summary>
[Collection("UiText")]
public sealed class DeskShelfHostTests : IDisposable
{
    private static readonly ShelfScreen Screen = new("path:laptop", new Rect(0, 0, 1920, 1040), 1, Primary: true);
    private static readonly DeskShelvesSettings On = new() { Enabled = true };
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dockhaven-shelfhost-" + Guid.NewGuid().ToString("N"));
    private readonly List<Action> _later = [];
    private readonly List<(bool Move, IReadOnlyList<string> Files, string Folder)> _asked = [], _done = [];
    private readonly List<string> _told = [];
    private bool _yes = true, _transfers = true;

    private string Layout => Path.Combine(_root, "desktop-shelves.json");
    private string Folder => Path.Combine(_root, "view");

    public DeskShelfHostTests() => Directory.CreateDirectory(Folder);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private DeskShelfHost Host() => new(Layout, () => [Screen], windows: false)
    {
        Later = _later.Add,
        AskTransfer = (move, files, folder) => { _asked.Add((move, files, folder)); return _yes; },
        Transfer = (files, folder, move) => { _done.Add((move, files, folder)); return Task.FromResult(_transfers); },
        AskRemove = _ => _yes,
        Tell = (_, text) => _told.Add(text)
    };

    private (DeskShelfHost Host, Shelf Shelf) Started()
    {
        var host = Host();
        host.Apply(On);
        return (host, Assert.Single(host.Shelves));
    }

    private string File_(string name)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, name);
        return path;
    }

    private void RunLater()
    {
        foreach (var action in _later.ToArray()) action();
        _later.Clear();
    }

    [Fact]
    public void WhileTheyAreOffNothingIsReadOrWritten()
    {
        var host = Host();
        host.Apply(null);
        host.Apply(new DeskShelvesSettings());
        Assert.Empty(host.Shelves);
        host.Dispose();
        Assert.False(File.Exists(Layout));
    }

    [Fact]
    public void TheFirstStartMakesOneShelfAndARemovedOneStaysRemoved()
    {
        var (host, shelf) = Started();
        Assert.NotEqual("", shelf.Name);
        host.Remove(shelf);
        host.Apply(new DeskShelvesSettings());
        host.Apply(On);
        Assert.Empty(host.Shelves);
        host.New();
        Assert.Single(host.Shelves);
        host.Dispose();
    }

    [Fact]
    public void SwitchingOffSavesTheShelvesAndBringsThemBack()
    {
        var (host, shelf) = Started();
        host.Rename(shelf, "Work");
        host.Rename(shelf, "  \t ");
        host.Apply(new DeskShelvesSettings());
        Assert.Empty(host.Shelves);
        Assert.Equal("Work", Assert.Single(DeskShelfStore.Load(Layout).Shelves).Name);
        host.Apply(On);
        Assert.Equal(shelf.Id, Assert.Single(host.Shelves).Id);
        host.Dispose();
    }

    [Fact]
    public void ADropOnAShelfAddsShortcutsAndTouchesNoFile()
    {
        var (host, shelf) = Started();
        var file = File_("notes.txt");
        var effect = host.Drop(shelf, [file], null, DragDropKeyStates.ShiftKey, DragDropEffects.All | DragDropEffects.Link);
        Assert.Equal(DragDropEffects.Link, effect);
        Assert.Equal(file, Assert.Single(shelf.Links).Target);
        RunLater();
        Assert.Empty(_asked);
        Assert.Empty(_done);
        Assert.Equal("notes.txt", File.ReadAllText(file));
        host.RemoveLink(shelf, shelf.Links[0]);
        Assert.Empty(shelf.Links);
        Assert.True(File.Exists(file));
        host.Dispose();
    }

    [Theory]
    [InlineData(true, DragDropKeyStates.None, true)]
    [InlineData(false, DragDropKeyStates.None, true)]
    [InlineData(true, DragDropKeyStates.ControlKey, false)]
    [InlineData(false, DragDropKeyStates.ControlKey, false)]
    public void ADropIntoAFolderViewDoesNothingUntilTheQuestionIsAnsweredWithYes(bool yes, DragDropKeyStates keys, bool move)
    {
        _yes = yes;
        var (host, shelf) = Started();
        var file = File_("report.pdf");
        var all = DragDropEffects.All | DragDropEffects.Link;
        Assert.Equal(DragDropEffects.Copy, host.DragOver(shelf, [file], Folder, keys, all));
        Assert.Empty(_later);
        // Never "move", or the program the file came from would delete it.
        Assert.Equal(DragDropEffects.Copy, host.Drop(shelf, [file], Folder, keys, all));
        Assert.Empty(_asked);
        Assert.Empty(_done);
        RunLater();
        Assert.Equal(move, Assert.Single(_asked).Move);
        Assert.Equal(yes ? 1 : 0, _done.Count);
        if (yes) Assert.Equal((move, Folder), (_done[0].Move, _done[0].Folder));
        Assert.Empty(shelf.Links);
        Assert.True(File.Exists(file));
        host.Dispose();
    }

    [Fact]
    public void ACopyThatFailsIsSaid()
    {
        _transfers = false;
        var (host, shelf) = Started();
        host.Drop(shelf, [File_("a.txt")], Folder, DragDropKeyStates.ControlKey, DragDropEffects.All);
        RunLater();
        Assert.Equal([UiText.Get("FolderStackDropFailed")], _told);
        host.Dispose();
    }

    [Fact]
    public void WhatAShelfDoesNotTakeIsSaidAfterTheDrop()
    {
        var (host, shelf) = Started();
        Assert.Equal(DragDropEffects.None, host.Drop(shelf, [File_("run.bat")], null, DragDropKeyStates.None, DragDropEffects.All));
        Assert.Empty(shelf.Links);
        Assert.Empty(_told);
        RunLater();
        Assert.Equal([UiText.Format("DeskShelfNotAdded", "run.bat")], _told);
        host.Dispose();
    }

    [Fact]
    public void AFolderViewIsALocalFolderAndIsAddedOnce()
    {
        var (host, shelf) = Started();
        host.AddView(shelf, Folder + Path.DirectorySeparatorChar);
        host.AddView(shelf, Folder.ToUpperInvariant());
        host.AddView(shelf, @"\\server\share");
        Assert.Equal([Folder], shelf.FolderViews);
        Assert.Equal([UiText.Get("DeskShelfNoNetwork")], _told);
        host.RemoveView(shelf, Folder);
        Assert.Empty(shelf.FolderViews);
        Assert.True(Directory.Exists(Folder));
        host.Dispose();
    }

    [Fact]
    public void ARuleIsTypedAsFileTypes()
    {
        var (host, shelf) = Started();
        host.SetRule(shelf, "PDF, *.docx; .png  zip");
        Assert.Equal([".pdf", ".docx", ".png", ".zip"], shelf.Extensions);
        host.SetRule(shelf, "  ");
        Assert.Empty(shelf.Extensions);
        host.Dispose();
    }

    [Fact]
    public void RemovingAShelfAsksFirstAndTouchesNoFile()
    {
        var (host, shelf) = Started();
        var file = File_("kept.txt");
        host.Add(shelf, [file]);
        host.AddView(shelf, Folder);
        _yes = false;
        host.Remove(shelf);
        Assert.Single(host.Shelves);
        _yes = true;
        host.Remove(shelf);
        Assert.Empty(host.Shelves);
        Assert.True(File.Exists(file));
        Assert.True(Directory.Exists(Folder));
        host.Dispose();
        Assert.Empty(DeskShelfStore.Load(Layout).Shelves);
    }

    [Fact]
    public void NothingIsAskedForADropIntoAFolderThatIsGone()
    {
        var (host, shelf) = Started();
        var gone = Path.Combine(_root, "gone");
        host.Drop(shelf, [File_("a.txt")], gone, DragDropKeyStates.ShiftKey, DragDropEffects.All);
        RunLater();
        // Windows' file engine would make the folder anew.
        Assert.Empty(_asked);
        Assert.Empty(_done);
        Assert.Equal([UiText.Get("DeskShelfMissing")], _told);
        host.Dispose();
    }

    [Fact]
    public void NothingIsCopiedWhenTheFolderGoesAwayWhileTheQuestionIsOpen()
    {
        var (host, shelf) = Started();
        host.AskTransfer = (_, _, _) => { Directory.Delete(Folder); return true; };
        host.Drop(shelf, [File_("a.txt")], Folder, DragDropKeyStates.ControlKey, DragDropEffects.All);
        RunLater();
        Assert.Empty(_done);
        Assert.Equal([UiText.Get("DeskShelfMissing")], _told);
        host.Dispose();
    }

    [Fact]
    public void ShelvesSwitchedOffWhileRemovingOneIsAskedAboutKeepIt()
    {
        var (host, shelf) = Started();
        host.AskRemove = _ => { host.Apply(new DeskShelvesSettings()); return true; };
        host.Remove(shelf);
        Assert.Equal(shelf.Id, Assert.Single(DeskShelfStore.Load(Layout).Shelves).Id);
        host.Dispose();
    }

    [Fact]
    public void ADamagedLayoutIsKeptAsideAndGetsNoNewShelf()
    {
        File.WriteAllText(Layout, "{ broken");
        var host = Host();
        host.Apply(On);
        Assert.Empty(host.Shelves);
        host.Dispose();
        Assert.Equal("{ broken", File.ReadAllText(Layout + ".bad"));
    }
}
