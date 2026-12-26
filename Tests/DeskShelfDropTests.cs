using System.IO;
using System.Windows;
using Dockhaven.DesktopWidgets;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public sealed class DeskShelfDropTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dockhaven-shelfdrop-" + Guid.NewGuid().ToString("N"));
    public DeskShelfDropTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [Fact]
    public void DroppingOnAShelfAddsShortcutsAndLeavesTheFilesWhereTheyAre()
    {
        var file = Path.Combine(_root, "Report.v2.pdf");
        File.WriteAllText(file, "x");
        var folder = Directory.CreateDirectory(Path.Combine(_root, "My.Folder")).FullName;
        var drop = DeskShelfRules.Drop([], [file, folder, "https://example.org/page"], null, control: false, shift: true);
        Assert.Equal(ShelfDropKind.Link, drop.Kind);
        Assert.Equal([("Report.v2", file), ("My.Folder", folder), ("example.org", "https://example.org/page")],
            drop.Links.Select(link => (link.Name, link.Target)));
        Assert.Empty(drop.Refused);
        Assert.Empty(drop.Files);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void ADriveIsNamedByItsPath() =>
        Assert.Equal(@"C:\", DeskShelfRules.Drop([], [@"C:\"], null, false, false).Links[0].Name);

    [Theory]
    [InlineData(@"C:\tools\run.ps1")]
    [InlineData(@"\\server\share\a.pdf")]
    [InlineData("just some dragged text")]
    public void WhatADockWouldNotOpenIsNotTakenAsAShortcut(string dropped)
    {
        var drop = DeskShelfRules.Drop([], [dropped], null, false, false);
        Assert.Equal(ShelfDropKind.Nothing, drop.Kind);
        Assert.Equal([dropped], drop.Refused);
        Assert.Empty(drop.Links);
    }

    [Fact]
    public void AShortcutTheShelfAlreadyHasIsNotAddedAgain()
    {
        var drop = DeskShelfRules.Drop([new ShelfLink { Target = @"C:\a\one.txt" }], [@"c:\A\ONE.txt", @"C:\a\two.txt", @"C:\a\two.txt"], null, false, false);
        Assert.Equal([@"C:\a\two.txt"], drop.Links.Select(link => link.Target));
        Assert.Equal(ShelfDropKind.Nothing, DeskShelfRules.Drop(drop.Links, [@"C:\a\two.txt"], null, false, false).Kind);
    }

    [Theory]
    [InlineData(@"C:\a\f.txt", @"C:\b", false, false, ShelfDropKind.AskMove)]   // Explorer would move this without a word
    [InlineData(@"C:\a\f.txt", @"D:\b", false, false, ShelfDropKind.AskCopy)]
    [InlineData(@"C:\a\f.txt", @"C:\b", true, false, ShelfDropKind.AskCopy)]
    [InlineData(@"C:\a\f.txt", @"D:\b", false, true, ShelfDropKind.AskMove)]
    [InlineData(@"C:\b\f.txt", @"C:\b", false, false, ShelfDropKind.Nothing)]
    public void DroppingIntoAFolderViewAlwaysAsksFirst(string file, string folder, bool control, bool shift, ShelfDropKind expected)
    {
        var drop = DeskShelfRules.Drop([], [file], folder, control, shift);
        Assert.Equal(expected, drop.Kind);
        Assert.Equal(expected == ShelfDropKind.Nothing ? [] : [file], drop.Files);
        Assert.Empty(drop.Links);
    }

    [Theory]
    [InlineData("https://example.org/a.pdf")]
    [InlineData("a.pdf")]
    public void OnlyWholeFilePathsGoIntoAFolder(string dropped) =>
        Assert.Equal(ShelfDropKind.Nothing, DeskShelfRules.Drop([], [dropped], @"C:\b", false, false).Kind);

    [Theory]
    [InlineData(ShelfDropKind.Link, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link, DragDropEffects.Link)]
    [InlineData(ShelfDropKind.Link, DragDropEffects.Copy | DragDropEffects.Move, DragDropEffects.Copy)]
    [InlineData(ShelfDropKind.Link, DragDropEffects.Move, DragDropEffects.None)]
    [InlineData(ShelfDropKind.AskMove, DragDropEffects.All, DragDropEffects.Copy)]
    [InlineData(ShelfDropKind.AskMove, DragDropEffects.Move, DragDropEffects.None)]
    [InlineData(ShelfDropKind.AskCopy, DragDropEffects.Copy | DragDropEffects.Link, DragDropEffects.Copy)]
    [InlineData(ShelfDropKind.Nothing, DragDropEffects.All, DragDropEffects.None)]
    public void TheProgramTheFilesCameFromNeverHearsThatTheyWereMoved(ShelfDropKind kind, DragDropEffects allowed, DragDropEffects answer) =>
        Assert.Equal(answer, DeskShelfRules.Answer(kind, allowed));
}
