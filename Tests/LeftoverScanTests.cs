using System.Diagnostics;
using System.IO;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>A registry that exists only in the test. Nothing here reads or writes the registry of this PC.</summary>
internal sealed class MadeUpRegistry : IRegistry
{
    private readonly Dictionary<RegKey, Dictionary<string, object>> _keys = [];

    internal static RegKey Machine(string path) => new(RegRoot.Machine, path);
    internal static RegKey User(string path) => new(RegRoot.User, path);

    internal RegKey Add(RegKey key, params (string Name, object Value)[] values)
    {
        _keys[key] = values.ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase);
        return key;
    }

    internal void Remove(RegKey key)
    {
        foreach (var below in _keys.Keys.Where(k => k == key || Below(k, key)).ToList()) _keys.Remove(below);
    }

    private static bool Below(RegKey key, RegKey parent) =>
        key.Root == parent.Root && key.Path.StartsWith(parent.Path + '\\', StringComparison.OrdinalIgnoreCase);

    public bool Exists(RegKey key) => _keys.Keys.Any(k => k == key || Below(k, key));

    public IReadOnlyList<string> SubKeys(RegKey key) =>
        _keys.Keys.Where(k => Below(k, key)).Select(k => k.Path[(key.Path.Length + 1)..].Split('\\')[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Keys this user may not open.</summary>
    internal readonly HashSet<RegKey> Locked = [];

    public IReadOnlyList<string>? OpenedSubKeys(RegKey key) => Locked.Contains(key) ? null : SubKeys(key);

    public IReadOnlyDictionary<string, object> Values(RegKey key) =>
        _keys.TryGetValue(key, out var values) ? values : new Dictionary<string, object>();
}

/// <summary>A made-up PC under %TEMP%: the roots, a few programs and a registry.</summary>
internal sealed class MadeUpPc : IDisposable
{
    private const string List = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";

    private readonly List<string> _junctions = [];
    internal readonly string Base;
    internal readonly MadeUpRegistry Registry = new();
    internal readonly LeftoverRoots Roots;

    internal MadeUpPc()
    {
        Base = PathNames.Long(Directory.CreateTempSubdirectory("dh-uninstall-").FullName);
        Roots = new LeftoverRoots([At("PF"), At("Data"), At("Local"), At(@"Local\Programs"), At("Roaming")],
            [At(@"Profile\Documents")], [At(@"Local\Own")], At("Windows"));
        foreach (var root in Roots.Folders) Directory.CreateDirectory(root);
    }

    internal string At(string relative) => Path.Combine(Base, relative);

    /// <summary>A folder with one file in it.</summary>
    internal string Folder(string relative)
    {
        var path = At(relative);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "file.txt"), "12345");
        return path;
    }

    internal string Junction(string relative, string target)
    {
        var link = At(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        mklink.WaitForExit();
        Assert.Equal(0, mklink.ExitCode);
        _junctions.Add(link);
        return link;
    }

    internal RegKey Install(string keyName, params (string Name, object Value)[] values) =>
        Registry.Add(MadeUpRegistry.Machine(List + keyName), values);

    internal IReadOnlyList<InstalledProgram> Programs => InstalledPrograms.Read(Registry);

    /// <summary>A program as its entry read before it was removed.</summary>
    internal static InstalledProgram Removed(string name, string publisher = "", string location = "", string icon = "", string uninstall = "") =>
        new(MadeUpRegistry.Machine(List + "gone"), name, publisher, "1.0", location, icon, uninstall, "", 0, false, false, false);

    internal LeftoverResult Find(InstalledProgram removed) => LeftoverScan.Find(removed, Programs, Roots, Registry, CancellationToken.None);

    internal LeftoverRules Rules => new(Programs, Roots, Registry);

    public void Dispose()
    {
        foreach (var link in _junctions) if (Directory.Exists(link)) Directory.Delete(link); // the link only
        Directory.Delete(Base, true);
    }
}

public sealed class LeftoverScanTests : IDisposable
{
    private readonly MadeUpPc _pc = new();

    public void Dispose() => _pc.Dispose();

    private static string[] Paths(LeftoverResult result) => result.Items.Select(i => i.Path).ToArray();

    // ---- The lists of installed programs and the uninstall command -------------------------------

    [Fact]
    public void AllThreeListsAreReadAndPartsOfWindowsAndUpdatesAreNotShown()
    {
        _pc.Install("a", ("DisplayName", "Alpha"), ("Publisher", "Acme"), ("EstimatedSize", 2), ("InstallLocation", @"C:\x\"));
        _pc.Registry.Add(MadeUpRegistry.Machine(@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\b"), ("DisplayName", "Beta"));
        _pc.Registry.Add(MadeUpRegistry.User(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\c"), ("DisplayName", "Gamma"));
        _pc.Install("hidden", ("DisplayName", "Part"), ("SystemComponent", 1));
        _pc.Install("update", ("DisplayName", "Fix"), ("ParentKeyName", "a"));
        _pc.Install("patch", ("DisplayName", "Patch"), ("ReleaseType", "Security Update"));
        _pc.Install("nameless", ("UninstallString", @"C:\x\u.exe"));

        var all = InstalledPrograms.Read(_pc.Registry);
        Assert.Equal(7, all.Count);
        Assert.Equal(["Alpha", "Beta", "Gamma"], InstalledPrograms.Shown(all).Select(p => p.Name));
        Assert.Equal(2048, all.Single(p => p.Name == "Alpha").Size);
    }

    [Theory]
    [InlineData(@"""C:\Program Files\A\un.exe"" /S", @"C:\Program Files\A\un.exe", "/S")]
    [InlineData(@"""C:\Program Files\A\un.exe""", @"C:\Program Files\A\un.exe", "")]
    [InlineData(@"C:\Program Files\A B\un.exe --uninstall --x=""y z""", @"C:\Program Files\A B\un.exe", @"--uninstall --x=""y z""")]
    [InlineData(@"C:\Program Files\A\un.exe", @"C:\Program Files\A\un.exe", "")]
    public void ACommandIsSplitIntoProgramAndArguments(string command, string program, string arguments)
    {
        var split = InstalledPrograms.Split(command, path => path == program);
        Assert.Equal((program, arguments), split);
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"""C:\a\un.exe")]
    [InlineData(@"""C:\a\un.exe""x /S")]
    [InlineData("C:\\a\\un.exe\r\n/S")]
    [InlineData(@"C:\Program Files\A\un /S")]
    public void ACommandThatCannotBeSplitSurelyIsRefused(string command) => Assert.Null(InstalledPrograms.Split(command, _ => true));

    private static InstalledProgram Entry(string command, bool msi = false, string key = "App", bool noRemove = false) =>
        new(MadeUpRegistry.Machine(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + key), "App", "", "", "", "", command, "", 0, msi, noRemove, false);

    private const string Product = "{1B5D3C52-4E5A-4F39-9C76-2B6F0E5E7A11}";

    [Theory]
    [InlineData("MsiExec.exe /I" + Product, false, "App")]
    [InlineData("MsiExec.exe /X" + Product + " /qn REBOOT=Force", false, Product)]
    [InlineData(@"""C:\Windows\System32\msiexec.exe"" /x " + Product, true, Product)]
    [InlineData("", true, Product)]
    public void AnMsiProgramIsRemovedByItsProductCodeAndNothingElse(string command, bool msi, string key)
    {
        var start = InstalledPrograms.Uninstaller(Entry(command, msi, key), _ => false)!;
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), start.FileName, ignoreCase: true);
        Assert.Equal("/x " + Product, start.Arguments);
    }

    [Theory]
    [InlineData("MsiExec.exe /qn", false, "App")]
    [InlineData("MsiExec.exe /X{not-a-code}", false, "App")]
    [InlineData("MsiExec.exe /X" + Product, false, "{00000000-4E5A-4F39-9C76-2B6F0E5E7A11}")] // another program's code
    [InlineData("", true, "App")]
    [InlineData("", false, Product)]
    public void AnMsiCommandWithoutItsOwnProductCodeIsRefused(string command, bool msi, string key) =>
        Assert.Null(InstalledPrograms.Uninstaller(Entry(command, msi, key), _ => true));

    [Theory]
    [InlineData(@"cmd.exe /c del C:\x")]
    [InlineData(@"C:\Tools\cmd.exe /c C:\a\un.cmd")]
    [InlineData(@"""C:\Windows\System32\cmd.exe"" /c rd /s /q C:\x")]
    [InlineData(@"C:\Tools\powershell.exe -File C:\a\un.ps1")]
    [InlineData(@"C:\Tools\rundll32.exe dfshim.dll,ShArpMaintain x")]
    [InlineData(@"C:\Windows\System32\anything.exe /x")]
    [InlineData(@"rundll32.exe dfshim.dll,ShArpMaintain x")]
    [InlineData(@"\\server\share\un.exe")]
    [InlineData(@"""//server/share/un.exe""")]
    [InlineData(@"C:\a\un.bat")]
    [InlineData(@"""C:\a\un.cmd"" /S")]
    [InlineData(@"""..\un.exe""")]
    [InlineData(@"""%ProgramFiles%\A\un.exe""")]
    [InlineData(@"""C:\a\un.exe:stream""")]
    public void AnyOtherProgramIsNotStarted(string command) => Assert.Null(InstalledPrograms.Uninstaller(Entry(command), _ => true));

    [Fact]
    public void AnUninstallerMustBeThereAndAllowedToBeRemoved()
    {
        var start = InstalledPrograms.Uninstaller(Entry(@"C:\Program Files\A\un.exe /S"), _ => true)!;
        Assert.Equal(@"C:\Program Files\A\un.exe", start.FileName);
        Assert.Equal("/S", start.Arguments);
        Assert.True(start.UseShellExecute);
        Assert.Equal("", start.Verb);
        Assert.Null(InstalledPrograms.Uninstaller(Entry(@"""C:\Program Files\A\un.exe"""), _ => false));
        Assert.Null(InstalledPrograms.Uninstaller(Entry(@"""C:\Program Files\A\un.exe""", noRemove: true), _ => true));
    }

    [Fact]
    public async Task WaitingLastsUntilWhatTheUninstallerStartedHasEndedToo()
    {
        // 100 starts 200 and ends; 200 starts 300 and ends; 300 ends. 999 is something else.
        var steps = new Queue<(int, int)[]>(new (int, int)[][]
        {
            [(100, 1), (200, 100), (999, 1)], [(200, 100), (300, 200), (999, 1)], [(300, 200), (999, 1)], [(999, 1)]
        });
        var pauses = 0;
        await ProcessTree.Wait(100, () => steps.Dequeue(), _ => { pauses++; return Task.CompletedTask; }, CancellationToken.None);
        Assert.Equal(3, pauses);
        Assert.Empty(steps);
    }

    [Fact]
    public void TheRunningProcessesComeWithTheirParents()
    {
        var running = ProcessTree.Running(); // reading only
        Assert.Contains(running, p => p.Id == Environment.ProcessId && p.Parent > 0);
    }

    // ---- Names ------------------------------------------------------------------------------------

    [Theory]
    [InlineData("7-Zip 23.01 (x64)", "7zip")]
    [InlineData("Notepad++ (64-bit x64)", "notepad++")]
    [InlineData("Paint v2.1.3 beta", "paint")]
    public void NamesAreComparedWithoutVersionAndBitness(string name, string key) => Assert.Equal(key, LeftoverRules.Key(name));

    [Fact]
    public void ShortAndGeneralNamesFindNothing()
    {
        Assert.Empty(LeftoverRules.Names(MadeUpPc.Removed("Go"), true));
        Assert.Empty(LeftoverRules.Names(MadeUpPc.Removed("Setup"), true));
        Assert.Empty(LeftoverRules.Names(MadeUpPc.Removed(""), true));
    }

    // ---- What is found ----------------------------------------------------------------------------

    [Fact]
    public void FoldersComeWithTheRealReasonAndConfidence()
    {
        var installed = _pc.Folder(@"PF\Acme Paint");
        var icon = _pc.Folder(@"Data\PaintCache");
        var byName = _pc.Folder(@"Roaming\Acme\Paint");
        _pc.Folder(@"Roaming\Acme\Other");
        _pc.Folder(@"Roaming\Paint"); // without the maker's folder the short name is not enough
        _pc.Folder(@"Local\Unrelated");

        var found = _pc.Find(MadeUpPc.Removed("Acme Paint", "Acme Inc.", installed + @"\", icon + @"\paint.ico,0"));

        Assert.Equal([installed, icon, byName], Paths(found));
        Assert.Equal([Confidence.High, Confidence.Medium, Confidence.Low], found.Items.Select(i => i.Confidence));
        Assert.Equal([LeftoverReason.InstallFolder, LeftoverReason.ProgramFile, LeftoverReason.Name], found.Items.Select(i => i.Reason));
        Assert.All(found.Items, i => Assert.Equal(5, i.Size));
    }

    [Fact]
    public void NothingIsLookedForWhileTheProgramIsStillListed()
    {
        var installed = _pc.Folder(@"PF\Acme Paint");
        _pc.Install("gone", ("DisplayName", "Acme Paint"));
        Assert.Empty(_pc.Find(MadeUpPc.Removed("Acme Paint", location: installed)).Items);
    }

    [Fact]
    public void WhatAnotherProgramPointsToIsNeverShown()
    {
        var same = _pc.Folder(@"PF\Paint");                   // another program's install folder
        var around = _pc.Folder(@"Data\Paint");               // holds another program
        var inner = _pc.Folder(@"Data\Paint\Plugin");
        var host = _pc.Folder(@"Local\Host");                 // the removed program's folder lies inside another's
        var inside = _pc.Folder(@"Local\Host\Paint");
        var icon = _pc.Folder(@"Roaming\Paint");              // another program's icon is there
        _pc.Install("same", ("DisplayName", "One"), ("InstallLocation", same.ToUpperInvariant() + @"\"));
        _pc.Install("around", ("DisplayName", "Two"), ("UninstallString", $"{inner}\\un.exe /S"));
        _pc.Install("host", ("DisplayName", "Three"), ("InstallLocation", $"\"{host}\""));
        _pc.Install("icon", ("DisplayName", "Four"), ("DisplayIcon", icon + @"\x.ico,-2"), ("SystemComponent", 1));

        Assert.Empty(_pc.Find(MadeUpPc.Removed("Paint", location: inside)).Items);
        foreach (var path in new[] { same, around, inner, inside, icon }) Assert.Null(_pc.Rules.Folder(path));
    }

    [Fact]
    public void AFolderSharedByTheMakersOtherProgramsOrANamesakeIsNeverShown()
    {
        var maker = _pc.Folder(@"Data\Acme");
        var versions = _pc.Folder(@"Roaming\Python");
        _pc.Install("other", ("DisplayName", "Acme Sound"), ("Publisher", "Acme, LLC"));
        _pc.Install("py", ("DisplayName", "Python 3.12.1 (64-bit)"));

        Assert.Null(_pc.Rules.Folder(maker));
        Assert.Null(_pc.Rules.Folder(versions));
        Assert.Empty(_pc.Find(MadeUpPc.Removed("Acme", "Acme", maker)).Items);
        Assert.Empty(_pc.Find(MadeUpPc.Removed("Python 3.11.4 (64-bit)", location: versions)).Items);
    }

    [Theory]
    [InlineData(@"PF")]
    [InlineData(@"Local\Programs")]
    [InlineData(@"PF\Common Files")]
    [InlineData(@"PF\Common Files\Paint")]
    [InlineData(@"PF\Windows NT\Paint")]
    [InlineData(@"Data\Microsoft\Paint")]
    [InlineData(@"Data\Package Cache\Paint")]
    [InlineData(@"Local\Temp\Paint")]
    [InlineData(@"Local\Own")]
    [InlineData(@"Local\Own\logs")]
    [InlineData(@"Roaming\Dockhaven")]
    [InlineData(@"Profile\Documents")]
    [InlineData(@"Elsewhere\Paint")]
    public void ProtectedAndOutsideFoldersAreNeverShown(string relative)
    {
        var path = _pc.Folder(relative);
        Assert.Null(_pc.Rules.Folder(path));
        Assert.Empty(_pc.Find(MadeUpPc.Removed("Unrelated name", location: path)).Items);
    }

    [Fact]
    public void APathWrittenAnyOtherWayThanWindowsReadsItIsRefused()
    {
        var path = _pc.Folder(@"PF\Paint Program Folder");
        var rules = _pc.Rules;
        Assert.Equal(path, rules.Folder(path + @"\"));
        Assert.Equal(path, rules.Folder(path.ToUpperInvariant()), ignoreCase: true);
        foreach (var written in new[]
        {
            path + ".", path + " ", path + @"\..\Paint Program Folder", _pc.At(@"PF\.\Paint Program Folder"), _pc.At(@"PF\\Paint Program Folder"),
            path.Replace('\\', '/'), @"\\?\" + path, path + "::$INDEX_ALLOCATION", @"C:\", "C:", @"PF\Paint Program Folder", "", @"\\server\share\x"
        })
            Assert.Null(rules.Folder(written));
    }

    [Fact]
    public void AShortNameIsJudgedByTheLongOne()
    {
        var path = _pc.Folder(@"PF\Common Files");
        var buffer = new char[1024];
        var length = GetShortPathName(path, buffer, buffer.Length);
        var written = new string(buffer, 0, (int)length);
        // A drive can have short names switched off; then there is nothing to tell apart.
        Assert.Null(_pc.Rules.Folder(written));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint GetShortPathName(string path, char[] buffer, int size);

    [Fact]
    public void NoJunctionIsListedFollowedOrTakenAlong()
    {
        var outside = _pc.Folder("Outside");
        _pc.Folder(@"Outside\Paint");
        var itself = _pc.Junction(@"PF\Paint", outside);
        var onTheWay = _pc.Junction(@"Data\Acme", outside);
        var holds = _pc.Folder(@"Local\Paint");
        _pc.Junction(@"Local\Paint\inner", outside);

        Assert.Null(_pc.Rules.Folder(itself));
        Assert.Null(_pc.Rules.Folder(Path.Combine(onTheWay, "Paint")));
        var found = _pc.Find(MadeUpPc.Removed("Paint", "Acme", itself));
        Assert.Empty(found.Items);
        Assert.Equal(1, found.LeftOut); // the folder that holds one
        Assert.True(LeftoverScan.Measure(holds, CancellationToken.None).HasLink);
    }

    [Fact]
    public void AFolderThatAnotherProgramReachesThroughAJunctionIsKept()
    {
        var real = _pc.Folder(@"PF\Paint");
        var link = _pc.Junction("Shortcut", real);
        _pc.Install("other", ("DisplayName", "One"), ("InstallLocation", link));
        Assert.Null(_pc.Rules.Folder(real));
    }

    [Fact]
    public void AJunctionPartWayDownAnotherProgramsPathIsFollowed()
    {
        var real = _pc.Folder(@"PF\Vendor\Paint");
        var link = _pc.Junction("Shortcut", _pc.At(@"PF\Vendor"));
        _pc.Install("other", ("DisplayName", "One"), ("InstallLocation", Path.Combine(link, "Paint")));
        Assert.Null(_pc.Rules.Folder(real));
    }

    [Fact]
    public void WindowsAndTheFoldersAroundAPersonsOwnAreNeverShownEvenInsideARoot()
    {
        var windows = _pc.Folder(@"PF\WinDir\Paint");
        var around = _pc.Folder(@"Data\Mine");
        var own = _pc.Folder(@"Data\Mine\Papers");
        var rules = new LeftoverRules(_pc.Programs, _pc.Roots with { Windows = _pc.At(@"PF\WinDir"), Guarded = [own] }, _pc.Registry);
        foreach (var path in new[] { _pc.At(@"PF\WinDir"), windows }) Assert.Null(rules.Folder(path));
        foreach (var path in new[] { around, own }) Assert.Null(rules.Folder(path));
    }

    [Fact]
    public void AnotherProgramsFolderOutsideTheRootsStillCounts()
    {
        var elsewhere = _pc.At(@"Elsewhere\Tool");
        var key = _pc.Registry.Add(MadeUpRegistry.User(@"Software\Paint"), ("Path", elsewhere + @"\a.dll"));
        _pc.Install("other", ("DisplayName", "One"), ("InstallLocation", elsewhere));
        Assert.False(_pc.Rules.Key(key));
    }

    [Fact]
    public void AnotherProgramsFolderAboveTheRootsProtectsNothingInside()
    {
        // Like an entry that names the profile or C:\Users.
        var folder = _pc.Folder(@"PF\Paint");
        var key = _pc.Registry.Add(MadeUpRegistry.User(@"Software\Paint"), ("Path", folder));
        _pc.Install("base", ("DisplayName", "One"), ("InstallLocation", _pc.Base));
        _pc.Install("above", ("DisplayName", "Two"), ("InstallLocation", Path.GetDirectoryName(_pc.Base)!));
        Assert.Equal(folder, _pc.Rules.Folder(folder));
        Assert.True(_pc.Rules.Key(key));
    }

    [Fact]
    public void ADriveWindowsOrARootAsAnotherProgramsFolderProtectsNothingElse()
    {
        var folder = _pc.Folder(@"PF\Paint");
        var key = _pc.Registry.Add(MadeUpRegistry.User(@"Software\Paint"), ("Path", folder), ("Tool", _pc.At(@"Windows\a.exe")));
        foreach (var (name, location) in new[] { ("drive", Path.GetPathRoot(_pc.Base)!), ("windows", _pc.At("Windows")), ("root", _pc.At("PF")) })
            _pc.Install(name, ("DisplayName", "Program " + name), ("InstallLocation", location));
        Assert.Equal(folder, _pc.Rules.Folder(folder));
        Assert.True(_pc.Rules.Key(key));
    }

    [Fact]
    public void AKeyTooLargeToReadCountsAsNamingAnotherProgramButNotAsHoldingThisOne()
    {
        var key = _pc.Registry.Add(MadeUpRegistry.User(@"Software\Paint"));
        for (var i = 0; i < 600; i++) _pc.Registry.Add(key.Child("k" + i));
        var removed = MadeUpPc.Removed("Paint", location: _pc.At(@"PF\Paint"));
        Assert.Equal(LeftoverReason.Name, Assert.Single(_pc.Find(removed).Items).Reason);
        _pc.Install("other", ("DisplayName", "One"), ("InstallLocation", _pc.At(@"Data\One")));
        Assert.False(_pc.Rules.Key(key));
    }

    [Fact]
    public void AFolderHoldingAFolderNamedAfterAnInstalledProgramIsKept()
    {
        var folder = _pc.Folder(@"PF\Paint");
        _pc.Folder(@"PF\Paint\Sound Box 2.0");
        _pc.Install("other", ("DisplayName", "Sound Box")); // its entry names no folder
        Assert.Null(_pc.Rules.Folder(folder));
    }

    [Fact]
    public void ANetworkProgramIsNotEvenLookedFor()
    {
        var looked = 0;
        Assert.Null(InstalledPrograms.Uninstaller(Entry(@"\\server\share\un.exe /S"), _ => { looked++; return true; }));
        Assert.Null(InstalledPrograms.Uninstaller(Entry(@"""//server/share/un.exe"""), _ => { looked++; return true; }));
        Assert.Equal(0, looked);
    }

    [Fact]
    public void OnlyTheProgramsOwnKeysAreShown()
    {
        var location = _pc.At(@"PF\Paint"); // the uninstaller has removed it
        var mine = _pc.Registry.Add(MadeUpRegistry.User(@"Software\Paint"));
        var theirs = _pc.Registry.Add(MadeUpRegistry.Machine(@"SOFTWARE\Acme\Paint"));
        _pc.Registry.Add(MadeUpRegistry.Machine(@"SOFTWARE\Acme\Paint\Settings"), ("Dir", location + @"\bin"));
        var small = _pc.Registry.Add(MadeUpRegistry.Machine(@"SOFTWARE\WOW6432Node\Paint"), ("Dir", location + " Pro"));
        _pc.Registry.Add(MadeUpRegistry.Machine(@"SOFTWARE\Microsoft\Paint"));
        _pc.Registry.Add(MadeUpRegistry.Machine(@"SOFTWARE\Classes\Paint"));
        _pc.Registry.Add(MadeUpRegistry.User(@"Software\Acme\Sound"));

        var found = _pc.Find(MadeUpPc.Removed("Paint", "Acme", location));

        Assert.Equal([theirs, mine, small], found.Items.Select(i => i.Key));
        Assert.Equal([Confidence.High, Confidence.Low, Confidence.Low], found.Items.Select(i => i.Confidence));
        Assert.Equal(LeftoverReason.KeyHoldsFolder, found.Items[0].Reason);
    }

    [Theory]
    [InlineData(@"Software")]
    [InlineData(@"SOFTWARE\WOW6432Node")]
    [InlineData(@"SOFTWARE\Microsoft")]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run")]
    [InlineData(@"SOFTWARE\WOW6432Node\Classes")]
    [InlineData(@"SOFTWARE\Policies\Paint")]
    [InlineData(@"SOFTWARE\Windows Paint")]
    [InlineData(@"SOFTWARE\tigrisloop")]
    [InlineData(@"SOFTWARE\Dockhaven")]
    [InlineData(@"SYSTEM\Paint")]
    [InlineData(@"SOFTWARE\Paint\..\Microsoft")]
    [InlineData(@"SOFTWARE\Paint ")]
    [InlineData(@"SOFTWARE\Acme")]          // the maker of an installed program
    [InlineData(@"SOFTWARE\Sound Studio")]  // an installed program
    [InlineData(@"SOFTWARE\Shared Paint")]  // names another program's folder
    public void SharedAndForeignKeysAreRefused(string path)
    {
        var other = _pc.Folder(@"PF\Sound Studio");
        _pc.Install("other", ("DisplayName", "Sound Studio"), ("Publisher", "Acme"), ("InstallLocation", other));
        var key = _pc.Registry.Add(MadeUpRegistry.Machine(path), ("Path", path.EndsWith("Shared Paint") ? other + @"\a.dll" : "x"));
        Assert.False(_pc.Rules.Key(key));
    }
}
