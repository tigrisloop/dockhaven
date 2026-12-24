using System.IO;
using System.Windows.Automation;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")] // compares texts; must not run while a language test switches the language
public sealed class FirstRunTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dh-firstrun-").FullName;
    private string Data => Path.Combine(_folder, "data");
    private string Marker => Path.Combine(_folder, "dockhaven-first-run");
    private int _asked;
    private readonly List<(bool Startup, bool ReplaceTaskbar)> _applied = [];

    public FirstRunTests() => Directory.CreateDirectory(Data);
    public void Dispose() => Directory.Delete(_folder, true);

    /// <summary>One start of an installed copy. A given answer is saved the way the app saves it: into settings.json.</summary>
    private void Start(bool firstRun = false, bool migrated = false, bool startsAtSignIn = false, bool answered = true) =>
        FirstRun.Run(Marker, firstRun, migrated, Data, () => startsAtSignIn,
            () => { _asked++; return answered ? (true, false) : null; },
            choice => { _applied.Add(choice); File.WriteAllText(Path.Combine(Data, "settings.json"), "{}"); });

    [Fact]
    public void AFreshProfileIsAskedOnce()
    {
        File.WriteAllText(Marker, "");
        Start(firstRun: true);
        Assert.Equal(1, _asked);
        Assert.Equal((true, false), Assert.Single(_applied));
        Assert.False(File.Exists(Marker));
        Start();
        Start();
        Assert.Equal(1, _asked);
    }

    /// <summary>Velopack says "first run" and Setup leaves a marker: either one is enough.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void EitherSignOfANewInstallIsEnough(bool firstRun, bool marker)
    {
        if (marker) File.WriteAllText(Marker, "");
        Start(firstRun);
        Assert.Equal(1, _asked);
    }

    [Fact]
    public void AnOrdinaryStartAsksNothing()
    {
        Start();
        Assert.Equal(0, _asked);
    }

    /// <summary>
    /// 1.2.0 never asked, so its installs still carry the marker. The full dock writes feature-settings.json and not settings.json,
    /// so any of the settings files marks a returning user.
    /// </summary>
    [Theory]
    [InlineData("settings.json")]
    [InlineData("feature-settings.json")]
    [InlineData("desktop-widgets.json")]
    [InlineData("launchpad.json")]
    public void SomeoneWithSavedSettingsIsNotAsked(string file)
    {
        File.WriteAllText(Path.Combine(Data, file), "{}");
        File.WriteAllText(Marker, "");
        Start(firstRun: true);
        Assert.Equal(0, _asked);
        Assert.False(File.Exists(Marker));
    }

    [Fact]
    public void NoQuestionAfterAnInnoMigration()
    {
        File.WriteAllText(Marker, "");
        Start(firstRun: true, migrated: true);
        Assert.Equal(0, _asked);
        Assert.False(File.Exists(Marker));
    }

    /// <summary>With a startup entry Windows may have started Dockhaven at sign-in with nobody there.</summary>
    [Fact]
    public void NoQuestionWhenDockhavenAlreadyStartsAtSignIn()
    {
        File.WriteAllText(Marker, "");
        Start(firstRun: true, startsAtSignIn: true);
        Assert.Equal(0, _asked);
        Assert.False(File.Exists(Marker));
    }

    [Fact]
    public void ClosingDockhavenWhileAskedSavesNothingSoTheNextStartAsksAgain()
    {
        File.WriteAllText(Marker, "");
        Start(answered: false);
        Assert.Empty(_applied);
        Assert.True(File.Exists(Marker));
        Start();
        Assert.Equal(2, _asked);
        Assert.Single(_applied);
    }

    /// <summary>The taskbar choice comes from the same file the Inno setup copies.</summary>
    [Fact]
    public void TheTaskbarDefaultsAreInTheProgram()
    {
        using var stream = typeof(App).Assembly.GetManifestResourceStream("taskbar-defaults.json");
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream);
        Assert.True(Preferences.Parse(reader.ReadToEnd())!.ReplaceTaskbar);
    }

    /// <summary>1.2.0 never showed this window on a normal start, and it now opens before any theme is applied.</summary>
    [Fact]
    public void TheQuestionBuildsBeforeAnyThemeWithBothChoicesTickedAndNamed() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var (dialog, startup, taskbar) = GlassDialog.BuildInstallOptions();
        Assert.True(startup.IsChecked);
        Assert.True(taskbar.IsChecked);
        Assert.Equal(UiText.Get("InstallStartup"), AutomationProperties.GetName(startup));
        Assert.Equal(UiText.Get("InstallTaskbar"), AutomationProperties.GetName(taskbar));
    });

    private static string Source(string file)
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return File.ReadAllText(Path.Combine(root!, file));
    }

    /// <summary>
    /// The start-up cannot be run in a test, so its source is read: 1.2.0 called the first-run question only from --report-issue.
    /// The one call must be on the normal start, after a second copy has left and before the docks (which save settings) are built.
    /// </summary>
    [Fact]
    public void TheNormalStartAsksAfterTheSecondCopyLeftAndBeforeAnythingSaves()
    {
        var source = Source("App.xaml.cs");
        var call = source.IndexOf("CompleteFirstInstall(", StringComparison.Ordinal);
        var secondCopy = source.IndexOf("if (!created)", StringComparison.Ordinal);
        var docks = source.IndexOf("SyncDisplays();\n        ApplyOptions();\n        // Not needed", StringComparison.Ordinal);
        if (docks < 0) docks = source.IndexOf("SyncDisplays();\r\n        ApplyOptions();\r\n        // Not needed", StringComparison.Ordinal);
        Assert.True(secondCopy > 0 && docks > 0, "the anchors of this test moved");
        Assert.True(call > secondCopy && call < docks, "the first-run question is not on the normal start");
        Assert.Equal(call, source.LastIndexOf("CompleteFirstInstall(", StringComparison.Ordinal));
    }
}
