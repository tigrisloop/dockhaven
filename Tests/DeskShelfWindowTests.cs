using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.DesktopWidgets;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>A shelf's window, built and drawn without ever being shown.</summary>
[Collection("UiText")]
public sealed class DeskShelfWindowTests : IDisposable
{
    private static readonly ShelfScreen Screen = new("path:laptop", new Rect(0, 0, 1920, 1040), 1, Primary: true);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dockhaven-shelfwindow-" + Guid.NewGuid().ToString("N"));
    private string Folder => Path.Combine(_root, "Scans");
    public DeskShelfWindowTests() => Directory.CreateDirectory(Folder);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private string File_(string name)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, name);
        return path;
    }

    private void Window(Shelf shelf, Action<DeskShelfWindow, List<string>> body) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var host = new DeskShelfHost(Path.Combine(_root, "desktop-shelves.json"), () => [Screen], windows: false);
        var launched = new List<string>();
        var window = new DeskShelfWindow(host, shelf) { Launch = launched.Add };
        try
        {
            window.ShelfChanged(false);
            body(window, launched);
        }
        finally
        {
            window.ClosingByHost = true;
            window.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    private static IEnumerable<T> All<T>(DependencyObject node) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        {
            if (child is UIElement { Visibility: not Visibility.Visible }) continue;
            if (child is T found) yield return found;
            foreach (var deeper in All<T>(child)) yield return deeper;
        }
    }

    private static List<string> Texts(DeskShelfWindow window) => All<TextBlock>(window).Select(t => t.Text).ToList();

    private static List<string> Buttons(DeskShelfWindow window) => All<Button>(window).Select(AutomationProperties.GetName).ToList();

    private static Shelf Filled(string folder, params string[] links) => new()
    {
        Name = "Work", Display = "path:laptop", FolderViews = { folder },
        Links = links.Select(link => new ShelfLink { Name = Path.GetFileNameWithoutExtension(link), Target = link }).ToList()
    };

    [Fact]
    public void AnEmptyShelfSaysWhatItTakesAndThatNothingIsMoved() => Window(new Shelf { Name = "Work" }, (window, _) =>
    {
        Assert.Contains("Work", Texts(window));
        Assert.Contains(UiText.Get("DeskShelfHint"), Texts(window));
        Assert.Contains(UiText.Get("DeskShelfRollUp"), Buttons(window));
        Assert.Contains(UiText.Get("DeskShelfMenu"), Buttons(window));
    });

    [Fact]
    public void ShortcutsAndTheFolderViewAreShownByName() => Window(Filled(Folder, @"C:\a\plan.pdf"), (window, _) =>
    {
        window.Listed(Folder, new ShelfFolder([new ShelfEntry(Path.Combine(Folder, "scan.pdf"), "scan.pdf", false, false)], 3, false));
        Assert.Contains("plan", Buttons(window));
        Assert.Contains("scan", Buttons(window));
        Assert.Contains("Scans", Texts(window));
        Assert.Contains(UiText.Format("DeskShelfMore", 3), Texts(window));
    });

    [Fact]
    public void AFolderThatCannotBeReachedSaysSo() => Window(Filled(Folder), (window, _) =>
    {
        window.Listed(Folder, new ShelfFolder([], 0, true));
        Assert.Contains(UiText.Get("DeskShelfMissing"), Texts(window));
    });

    [Fact]
    public void ARolledShelfShowsItsNameOnlyAndWatchesNothing()
    {
        var shelf = Filled(Folder, @"C:\a\plan.pdf");
        Window(shelf, (window, _) =>
        {
            window.SetLive(true);
            Assert.Equal([Folder], window.Watched);
            shelf.Rolled = true;
            window.ShelfChanged(false);
            Assert.Empty(window.Watched);
            Assert.DoesNotContain("plan", Buttons(window));
            Assert.Contains(UiText.Get("DeskShelfUnroll"), Buttons(window));
            Assert.Equal(52 + 32, window.Height);
            shelf.Rolled = false;
            window.ShelfChanged(false);
            Assert.Equal([Folder], window.Watched);
            window.SetLive(false);
            Assert.Empty(window.Watched);
        });
    }

    [Fact]
    public void AFolderViewThatIsRemovedIsNoLongerWatched()
    {
        var shelf = Filled(Folder);
        Window(shelf, (window, _) =>
        {
            window.SetLive(true);
            shelf.FolderViews.Clear();
            window.ShelfChanged(false);
            Assert.Empty(window.Watched);
        });
    }

    [Fact]
    public void AShortcutAndAFolderViewKeepTheirOwnMenus() => Window(Filled(Folder, @"C:\a\plan.pdf"), (window, _) =>
    {
        window.Listed(Folder, new ShelfFolder([], 0, false));
        var shortcut = All<Button>(window).Single(button => AutomationProperties.GetName(button) == "plan");
        var view = All<TextBlock>(window).Single(text => text.Text == "Scans");
        var name = All<TextBlock>(window).Single(text => text.Text == "Work");
        Assert.True(DeskShelfWindow.HasOwnMenu((DependencyObject)shortcut.Content));
        Assert.True(DeskShelfWindow.HasOwnMenu(view));
        Assert.False(DeskShelfWindow.HasOwnMenu(name));
    });

    [Fact]
    public void OnlyWhatTheShortcutPolicyAllowsIsOpened()
    {
        var program = File_("tool.exe");
        var script = File_("run.bat");
        Window(Filled(Folder), (window, launched) =>
        {
            window.Open(program);
            window.Open("https://example.org/");
            window.Open(script);
            window.Open(@"\\server\share\tool.exe");
            window.Open("file:///C:/Windows");
            Assert.Equal([program, "https://example.org/"], launched);
            window.Open(Path.Combine(_root, "gone.txt"));
            Assert.Equal(2, launched.Count);
            Assert.Contains(UiText.Get("DeskShelfLinkMissing"), Texts(window));
        });
    }

    [Fact]
    public void TheIconOfAnOnlineOnlyFileIsAskedForAsSuch()
    {
        var cloud = File_("cloud.pdf");
        File.SetAttributes(cloud, FileAttributes.Offline);
        var here = File_("here.pdf");
        Window(Filled(Folder, cloud, here), (window, _) =>
        {
            var asked = new List<(string, bool)>();
            window.IconFor = (target, _, online) => { asked.Add((Path.GetFileName(target), online)); return null; };
            window.Listed(Folder, new ShelfFolder([new ShelfEntry(Path.Combine(Folder, "far.pdf"), "far.pdf", false, true)], 0, false));
            window.LoadIcons();
            Assert.Equal([("cloud.pdf", true), ("far.pdf", true), ("here.pdf", false)], asked.Order().ToList());
        });
    }

    [Fact]
    public void WhatIsDraggedOntoAShelfIsReadAsFilesOrAsAWebAddress() => Sta.Run(() =>
    {
        Assert.Equal([@"C:\a\one.txt"], DeskShelfWindow.Targets(new DataObject(DataFormats.FileDrop, new[] { @"C:\a\one.txt" })));
        Assert.Equal(["https://example.org/a"], DeskShelfWindow.Targets(new DataObject(DataFormats.UnicodeText, " https://example.org/a ")));
        Assert.Empty(DeskShelfWindow.Targets(new DataObject(DataFormats.UnicodeText, "buy milk")));
        Assert.Empty(DeskShelfWindow.Targets(new DataObject(DataFormats.UnicodeText, @"C:\a\one.txt")));
    });

    [Fact]
    public void ADragOutOfAShelfOffersNoMove() => Sta.Run(() =>
    {
        var (file, effects) = DeskShelfWindow.DragOut(@"C:\a\one.txt");
        Assert.Equal(DragDropEffects.Copy | DragDropEffects.Link, effects);
        Assert.Equal([@"C:\a\one.txt"], Assert.IsType<string[]>(file.GetData(DataFormats.FileDrop)));
        var (page, _) = DeskShelfWindow.DragOut("https://example.org/a");
        Assert.Equal("https://example.org/a", page.GetData(DataFormats.UnicodeText));
    });

    [Fact]
    public void AShelfFitsTheDisplayItIsOnAndKeepsItsSizeForTheWayBack() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        IReadOnlyList<ShelfScreen> screens = [Screen];
        var host = new DeskShelfHost(Path.Combine(_root, "desktop-shelves.json"), () => screens, windows: false);
        host.Apply(new DeskShelvesSettings { Enabled = true });
        var shelf = Assert.Single(host.Shelves);
        shelf.Places[Screen.Key] = new ShelfPlace(100, 100, 600, 500);
        var window = new DeskShelfWindow(host, shelf);
        try
        {
            window.PlaceOnScreen();
            Assert.Equal((632, 532), (window.Width, window.Height));
            // Another display, or another resolution of this one.
            screens = [new ShelfScreen("path:small", new Rect(0, 0, 400, 300), 1, Primary: true)];
            host.Rearrange();
            window.PlaceOnScreen();
            Assert.Equal((432, 332), (window.Width, window.Height));
            // At 150 % the same pixels hold fewer DIPs.
            screens = [new ShelfScreen(Screen.Key, new Rect(0, 0, 750, 600), 1.5, Primary: true)];
            host.Rearrange();
            window.PlaceOnScreen();
            Assert.Equal((532, 432), (window.Width, window.Height));
            screens = [Screen];
            host.Rearrange();
            window.PlaceOnScreen();
            Assert.Equal((632, 532), (window.Width, window.Height));
        }
        finally
        {
            window.ClosingByHost = true;
            window.Close();
            host.Dispose();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    [Fact]
    public void TheNameQuestionStartsWithTheNameItHas() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var (dialog, box) = GlassDialog.BuildText("title", "Name of the shelf", "Work", "OK", "Cancel");
        Assert.Equal("Work", box.Text);
        Assert.Equal("Name of the shelf", AutomationProperties.GetName(box));
        dialog.Close();
        Dispatcher.CurrentDispatcher.InvokeShutdown();
    });

    /// <summary>Set DOCKHAVEN_SHELF_PNG to a folder to look at a shelf in each language (needs the pending texts).</summary>
    [Fact]
    public void AShelfCanBeDrawn()
    {
        var program = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        var shelf = Filled(Folder, program, "https://example.org/");
        foreach (var name in new[] { "scan 2026.pdf", "letter.docx", "photo of the site.jpg" }) File.WriteAllText(Path.Combine(Folder, name), "x");
        Directory.CreateDirectory(Path.Combine(Folder, "Older"));
        Window(shelf, (window, _) =>
        {
            var listing = DeskShelfRules.Read(Folder, []) with { More = 12 };
            window.Listed(Folder, listing);
            window.PlaceOnScreen();
            window.LoadIcons();
            var content = (FrameworkElement)window.Content;
            content.Width = window.Width;
            content.Height = 420;
            content.Measure(new Size(content.Width, content.Height));
            content.Arrange(new Rect(content.DesiredSize));
            content.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)content.Width * 2, (int)content.Height * 2, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(content);
            Assert.True(bitmap.PixelWidth > 0);
            if (Environment.GetEnvironmentVariable("DOCKHAVEN_SHELF_PNG") is not { Length: > 0 } path) return;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(path);
            encoder.Save(file);
        });
    }
}
