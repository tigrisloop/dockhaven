using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Quick Look for Explorer. No test opens an Explorer window, reads the real selection or hooks the real keyboard.</summary>
public sealed class QuickLookTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dockhaven-quicklook-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void OffAtFirst() => Assert.False(new QuickLookSettings().Enabled);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ARestoreNeverSwitchesTheHookOn_AndKeepsWhatThisPcHas(bool here, bool expected)
    {
        var pc = Path.Combine(_folder, "pc");
        Directory.CreateDirectory(pc);
        var file = Path.Combine(pc, "feature-settings.json");
        File.WriteAllText(file, $$"""{ "QuickLook": { "Enabled": {{(here ? "true" : "false")}} } }""");
        var zip = Path.Combine(_folder, "backup.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry("feature-settings.json").Open()))
            writer.Write("""{ "QuickLook": { "Enabled": true } }""");

        SettingsBackup.Import(pc, zip);

        var restored = JsonNode.Parse(File.ReadAllText(file))!["QuickLook"];
        Assert.Equal(expected, restored?["Enabled"]?.GetValue<bool>() ?? false);
    }

    [Theory]
    // The file list of an Explorer window and the icons of the desktop.
    [InlineData("CabinetWClass", "DirectUIHWND", "SHELLDLL_DefView", (int)ShellPlace.Folder)]
    [InlineData("CabinetWClass", "SysListView32", "SHELLDLL_DefView", (int)ShellPlace.Folder)]
    [InlineData("Progman", "SysListView32", "SHELLDLL_DefView", (int)ShellPlace.Desktop)]
    [InlineData("WorkerW", "SysListView32", "SHELLDLL_DefView", (int)ShellPlace.Desktop)]
    // Renaming, in a folder and on the desktop.
    [InlineData("CabinetWClass", "Edit", "DirectUIHWND", (int)ShellPlace.None)]
    [InlineData("Progman", "Edit", "SysListView32", (int)ShellPlace.None)]
    // The search box of Windows 10, the boxes of Windows 11, the folder tree.
    [InlineData("CabinetWClass", "DirectUIHWND", "SearchEditBoxWrapperClass", (int)ShellPlace.None)]
    [InlineData("CabinetWClass", "Windows.UI.Input.InputSite.WindowClass", "Microsoft.UI.Content.DesktopChildSiteBridge", (int)ShellPlace.None)]
    [InlineData("CabinetWClass", "SysTreeView32", "NamespaceTreeControl", (int)ShellPlace.None)]
    // A file dialog, another program, nothing focused.
    [InlineData("#32770", "DirectUIHWND", "SHELLDLL_DefView", (int)ShellPlace.None)]
    [InlineData("Notepad", "SysListView32", "SHELLDLL_DefView", (int)ShellPlace.None)]
    [InlineData("CabinetWClass", "", "", (int)ShellPlace.None)]
    public void SpaceCountsOnlyInTheFileList(string window, string control, string parent, int place) =>
        Assert.Equal((ShellPlace)place, ExplorerSelection.PlaceOf(new(window, control, parent, 0, false)));

    [Theory]
    [InlineData(0x1u, false)] // a blinking caret
    [InlineData(0x2u, false)] // moving or sizing
    [InlineData(0x4u, false)] // a menu
    [InlineData(0x8u, false)] // the system menu
    [InlineData(0x10u, false)] // a right-click menu
    [InlineData(0x0u, true)] // a caret: something takes text
    public void ACaretOrAMenuMeansSpaceIsNotForThePreview(uint flags, bool caret) =>
        Assert.Equal(ShellPlace.None, ExplorerSelection.PlaceOf(new("CabinetWClass", "DirectUIHWND", "SHELLDLL_DefView", flags, caret)));

    [Fact]
    public void OnlyTheOneTabThatHoldsTheKeyboardCounts()
    {
        // Windows 11 lists every tab with the window's handle.
        Assert.Equal(1, ExplorerSelection.VisibleTab([(100, false), (100, true), (200, false)], 100));
        Assert.Equal(-1, ExplorerSelection.VisibleTab([(100, false), (100, false)], 100));
        Assert.Equal(-1, ExplorerSelection.VisibleTab([(100, true), (100, true)], 100));
        Assert.Equal(-1, ExplorerSelection.VisibleTab([(200, true)], 100));
        Assert.Equal(-1, ExplorerSelection.VisibleTab([], 100));
    }

    [Fact]
    public void FoldersAndThingsWithoutAFilePathAreLeftOut()
    {
        var files = ExplorerSelection.Previewable([
            (@"C:\a.txt", false), (@"C:\folder", true), ("::{645FF040-5081-101B-9F08-00AA002F954E}", false), (null, false), ("", false),
            (@"\\server\share\b.png", false), ("relative.txt", false)]);
        Assert.Equal([@"C:\a.txt", @"\\server\share\b.png"], files);
        Assert.Equal(100, ExplorerSelection.Previewable(Enumerable.Range(0, 500).Select(i => ((string?)$@"C:\{i}.txt", false))).Length);
    }

    private const string PeekOn = """{ "properties": { "EnableSpaceToActivate": { "value": true } } }""";

    [Theory]
    [InlineData("""{ "enabled": { "Peek": true } }""", PeekOn, true, true)]
    [InlineData("""{ "enabled": { "Peek": true } }""", PeekOn, false, false)] // PowerToys is not running
    [InlineData("""{ "enabled": { "Peek": false } }""", PeekOn, true, false)]
    [InlineData("""{ "enabled": { "Peek": true } }""", """{ "properties": { "EnableSpaceToActivate": { "value": false } } }""", true, false)]
    // As PowerToys reads its own files: settings from before the option mean off, no settings at all mean on.
    [InlineData("""{ "enabled": { "Peek": true } }""", """{ "properties": { "ActivationShortcut": { "ctrl": true, "code": 32 } } }""", true, false)]
    [InlineData(null, null, true, true)]
    [InlineData("""{ "enabled": { } }""", "{}", true, true)]
    [InlineData("not json", "not json", true, true)] // cannot tell: leave Space to it
    [InlineData("""{ "enabled": { "Peek": false } }""", "not json", true, false)]
    [InlineData("[1]", """{ "properties": 5 }""", true, false)]
    public void PowerToysPeekKeepsSpaceWhenItsOptionIsOn(string? general, string? peek, bool running, bool expected) =>
        Assert.Equal(expected, QuickLookHost.PeekHoldsSpace(general, peek, running));

    [Fact]
    public void ThePowerToysSettingsAreReadFromItsFolder()
    {
        Assert.True(QuickLookHost.PeekHoldsSpace(_folder, running: true)); // nothing saved yet: PowerToys starts with both on
        Directory.CreateDirectory(Path.Combine(_folder, "Peek"));
        File.WriteAllText(Path.Combine(_folder, "Peek", "settings.json"), """{ "properties": { "EnableSpaceToActivate": { "value": false } } }""");
        Assert.False(QuickLookHost.PeekHoldsSpace(_folder, running: true));
    }
}
