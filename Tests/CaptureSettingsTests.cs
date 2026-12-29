using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The save folder of Capture Studio: what loads, what a backup holds, and the controls in Settings.</summary>
[Collection("UiText")]
public sealed class CaptureSettingsTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dockhaven-capture-settings-");
    public void Dispose() => _root.Delete(true);

    private DockSettingsStore Store(string pc) => new(Path.Combine(_root.CreateSubdirectory(pc).FullName, "feature-settings.json"));

    private string? Folder(string pc) => Store(pc).Load().Settings.Capture?.SaveFolder;

    [Theory]
    [InlineData(@"D:\Shots", @"D:\Shots")]
    [InlineData(@"\\server\share", null)]
    [InlineData("shots", null)]
    public void AFolderFromAFileIsKeptOnlyWhenItIsAFullLocalPath(string written, string? loaded)
    {
        var folder = _root.CreateSubdirectory("pc").FullName;
        File.WriteAllText(Path.Combine(folder, "feature-settings.json"), $$"""{ "Capture": { "SaveFolder": {{System.Text.Json.JsonSerializer.Serialize(written)}} } }""");
        Assert.Equal(loaded, Folder("pc"));
    }

    [Fact]
    public void ABackupHoldsNoSaveFolderAndARestoreKeepsTheOneOfThisPc()
    {
        Assert.Null(Store("pc").Save(new DockSettings(Capture: new CaptureSettings { SaveFolder = @"D:\Mine\Shots" })));
        var zip = Path.Combine(_root.FullName, "backup.zip");
        SettingsBackup.Export(Path.Combine(_root.FullName, "pc"), zip);
        using (var archive = ZipFile.OpenRead(zip))
        using (var reader = new StreamReader(archive.GetEntry("feature-settings.json")!.Open()))
            Assert.DoesNotContain("Shots", reader.ReadToEnd());

        SettingsBackup.Import(Path.Combine(_root.FullName, "pc"), zip);
        Assert.Equal(@"D:\Mine\Shots", Folder("pc"));
    }

    [Fact]
    public void ABackupSomebodyElseMadeChoosesNoSaveFolder()
    {
        var zip = Path.Combine(_root.FullName, "made.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry("feature-settings.json").Open()))
            writer.Write("""{ "Capture": { "SaveFolder": "D:\\Theirs" } }""");
        _root.CreateSubdirectory("new");
        Assert.Null(Store("mine").Save(new DockSettings(Capture: new CaptureSettings { SaveFolder = @"D:\Mine" })));

        SettingsBackup.Import(Path.Combine(_root.FullName, "new"), zip);
        SettingsBackup.Import(Path.Combine(_root.FullName, "mine"), zip);

        Assert.Null(Folder("new"));
        Assert.Equal(@"D:\Mine", Folder("mine"));
    }

    [Fact]
    public void TheControlsShowChooseAndResetTheFolder() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var settings = new CaptureSettings();
        string? picked = @"D:\Shots", said = null;
        var panel = new StackPanel();
        var show = SettingsWindow.CaptureControls(panel, () => settings, change => settings = change(settings).Clean(),
            (text, _) => said = text, _ => picked);
        show();
        var all = ScreenReader.Walk(panel).ToList();
        var folder = all.OfType<TextBox>().Single();
        var buttons = all.OfType<Button>().ToList();
        Assert.All(buttons.Cast<DependencyObject>().Append(folder), c => Assert.NotEmpty(AutomationProperties.GetName(c)));
        Assert.True(folder.IsReadOnly);
        Assert.Equal(FlowDirection.LeftToRight, folder.FlowDirection);
        Assert.Equal(CaptureFile.Folder(null), folder.Text);
        void Click(int button) => buttons[button].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        Click(0);
        show();
        Assert.Equal((@"D:\Shots", @"D:\Shots"), (settings.SaveFolder, folder.Text));
        picked = null; // the person cancels
        Click(0);
        Assert.Equal(@"D:\Shots", settings.SaveFolder);
        picked = @"\\server\share";
        Click(0);
        Assert.Equal(@"D:\Shots", settings.SaveFolder);
        Assert.NotNull(said);
        Click(1);
        Assert.Null(settings.SaveFolder);
    });

    [Fact]
    public void ThePlaceIsInSettings() => Assert.NotNull(FeaturePages.ById("Capture")!.Builder);
}
