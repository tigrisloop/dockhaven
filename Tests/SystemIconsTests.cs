using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class SystemIconsTests
{
    [Fact]
    public void ThePackDecidesTheDefaultAndAChoiceAlwaysWins()
    {
        Assert.Equal("drawn:start", SystemIcons.Chosen(SystemIcon.Start, null, packOn: true));
        Assert.Equal(SystemIcons.Classic, SystemIcons.Chosen(SystemIcon.Start, null, packOn: false));
        var icons = new Dictionary<string, string> { ["DOCKHAVEN:notifications"] = "drawn:bell-light" };
        Assert.Equal("drawn:bell-light", SystemIcons.Chosen(SystemIcon.Notifications, icons, packOn: false));
    }

    [Theory]
    [InlineData("drawn:gone")]
    [InlineData(@"C:\no\such\picture.png")]
    [InlineData("nonsense")]
    public void AChoiceThatNoLongerWorksFallsBackToTheDefault(string saved) => Sta.Run(() =>
    {
        var icons = new Dictionary<string, string> { [SystemIcons.Key(SystemIcon.Apps)] = saved };
        var (picture, classic) = SystemIcons.Resolve(SystemIcon.Apps, icons, packOn: true);
        Assert.NotNull(picture);
        Assert.False(classic);
    });

    [Fact]
    public void EveryDrawnCandidateAndPackNameExists() => Sta.Run(() =>
    {
        Assert.True(MacIconPack.PackNames().Count > 40);
        // The pictures themselves load only inside the app (pack URIs name its assembly): the pack's own list says which exist.
        using var reader = new StreamReader(typeof(MacIconPack).Assembly.GetManifestResourceStream("GoldenGate.index")!);
        var index = reader.ReadToEnd().Split('\n').Select(line => line.Split('\t')).Where(fields => fields.Length > 1).Select(fields => fields[1]).ToHashSet();
        foreach (var icon in Enum.GetValues<SystemIcon>())
            foreach (var choice in SystemIcons.Candidates(icon))
                if (choice.StartsWith("drawn:", StringComparison.Ordinal)) Assert.NotNull(SystemIcons.Picture(icon, choice));
                else if (choice.StartsWith("pack:", StringComparison.Ordinal)) Assert.Contains(choice[5..], index);
    });

    [Fact]
    public void TheChoiceIsSavedAndLoadedWithTheSettings()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("dh-systemicons-").FullName, "feature-settings.json");
        var store = new DockSettingsStore(path);
        Assert.Null(store.Save(new DockSettings { CustomIcons = new Dictionary<string, string> { [SystemIcons.Key(SystemIcon.Start)] = "pack:filee" } }));
        Assert.Equal("pack:filee", SystemIcons.Chosen(SystemIcon.Start, store.Load().Settings.CustomIcons, packOn: true));
    }
}
