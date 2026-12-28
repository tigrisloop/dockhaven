using System.IO;
using System.Windows;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

/// <summary>
/// A drag out of a shelf offers copy and link only. The dock's own targets must keep to that: the shelf's file is never thrown
/// away or moved by one of them. The data objects are made up; nothing is dragged.
/// </summary>
public sealed class DeskShelfTargetTests : IDisposable
{
    private const DragDropEffects NoMove = DragDropEffects.Copy | DragDropEffects.Link;
    private const DragDropEffects Every = DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dockhaven-shelftarget-");

    public void Dispose() => _root.Delete(true);

    private static DataObject Files(params string[] paths) => new(DataFormats.FileDrop, paths);

    [Theory]
    [InlineData(NoMove, DragDropEffects.None)]
    [InlineData(DragDropEffects.Copy, DragDropEffects.None)]
    [InlineData(Every, DragDropEffects.Move)]
    public void TheBinTakesOnlyADragThatAllowsAMove(DragDropEffects allowed, DragDropEffects effect) =>
        Assert.Equal(effect, MainWindow.TrashEffect(Files(@"C:\a\one.txt"), allowed));

    [Fact]
    public void TheBinTakesNoText() => Assert.Equal(DragDropEffects.None, MainWindow.TrashEffect(new DataObject(DataFormats.UnicodeText, "x"), Every));

    [Theory]
    [InlineData(NoMove, DragDropKeyStates.None, FolderStacks.DropAction.Copy)]       // the same drive would move
    [InlineData(NoMove, DragDropKeyStates.ShiftKey, FolderStacks.DropAction.Copy)]
    [InlineData(DragDropEffects.Link, DragDropKeyStates.None, FolderStacks.DropAction.None)]
    [InlineData(DragDropEffects.Move, DragDropKeyStates.ControlKey, FolderStacks.DropAction.None)]
    [InlineData(Every, DragDropKeyStates.None, FolderStacks.DropAction.Move)]
    public void AFolderStackKeepsToWhatTheSourceAllows(DragDropEffects allowed, DragDropKeyStates keys, FolderStacks.DropAction action) =>
        Assert.Equal(action, FolderStackCard.ActionFor([@"C:\a\one.txt"], @"C:\b", keys, allowed));

    [Fact]
    public void WhetherAFolderGoesIntoItselfIsSeenWithoutAskingTheDisk() =>
        // Neither path is there: a slow disk is not asked while something is dragged over it.
        Assert.Equal(FolderStacks.DropAction.None, FolderStacks.Drop([@"Q:\gone\a"], @"Q:\gone\a\b", false, false));

    [Theory]
    [InlineData(NoMove)]
    [InlineData(DragDropEffects.Copy)]
    public void AFolderOnTheDockRefusesADragThatAllowsNoMove(DragDropEffects allowed) => Sta.Run(() =>
    {
        var file = Path.Combine(_root.FullName, "one.txt");
        File.WriteAllText(file, "x");
        var into = Directory.CreateDirectory(Path.Combine(_root.FullName, "into")).FullName;
        // Windows makes this object for a drop; it has no public constructor.
        var drop = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
            [Files(file), DragDropKeyStates.None, allowed, new System.Windows.Controls.Button(), new Point()], null)!;
        drop.RoutedEvent = DragDrop.DropEvent;
        Assert.True(DockItemDrop.Drop(drop, new DockApp("into", into)));
        Assert.Equal(DragDropEffects.None, drop.Effects);
        Assert.True(File.Exists(file));
        Assert.Empty(Directory.GetFiles(into));
    });
}
