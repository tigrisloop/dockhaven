using System.Diagnostics;
using System.IO;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>
/// Every step is a stand-in: nothing goes to the real Recycle Bin, no reg.exe runs, no key of this PC is touched. "Recycle"
/// deletes a folder the test itself made under %TEMP%.
/// </summary>
public sealed class LeftoverRemovalTests : IDisposable
{
    private readonly MadeUpPc _pc = new();
    private readonly List<string> _log = [];
    private readonly InstalledProgram _removed = MadeUpPc.Removed("Paint");
    private readonly string _folder, _second;
    private readonly RegKey _userKey, _machineKey;

    private bool _export = true, _forGood;
    private BinFate _fate = BinFate.Bin;
    private ElevatedResult _elevated = ElevatedResult.Done;
    private Action<string>? _recycle;
    private Action _exporting = () => { }, _asking = () => { };
    private Func<FolderFacts, BinFate>? _fateOf;

    public LeftoverRemovalTests()
    {
        _folder = _pc.Folder(@"PF\Paint");
        _second = _pc.Folder(@"Data\Paint");
        _userKey = _pc.Registry.Add(MadeUpRegistry.User(@"Software\Paint"));
        _machineKey = _pc.Registry.Add(MadeUpRegistry.Machine(@"SOFTWARE\Paint"));
    }

    public void Dispose() => _pc.Dispose();

    private Task<RemovalResult> Run(IReadOnlyList<Leftover>? ticked = null) => LeftoverRemoval.Run(_removed, ticked ?? _pc.Find(_removed).Items, new RemovalSteps
    {
        Programs = () => _pc.Programs,
        Roots = _pc.Roots,
        Registry = _pc.Registry,
        BackupFolder = _pc.At("Backups"),
        Export = (key, _) => { _log.Add("export " + key); _exporting(); return Task.FromResult(_export); },
        Fate = (_, facts) => _fateOf?.Invoke(facts) ?? _fate,
        AskForGood = path => { _log.Add("ask " + Path.GetFileName(path)); _asking(); return _forGood; },
        Recycle = path =>
        {
            _log.Add("recycle " + path);
            if (_recycle is { } other) other(path);
            else Directory.Delete(path, true);
            return Task.CompletedTask;
        },
        DeleteUserKey = key => { _log.Add("delete " + key); _pc.Registry.Remove(key); },
        DeleteMachineKey = key =>
        {
            _log.Add("elevated " + key);
            if (_elevated == ElevatedResult.Done) _pc.Registry.Remove(key);
            return Task.FromResult(_elevated);
        }
    });

    [Fact]
    public async Task EveryKeyIsSavedBeforeAnythingGoes()
    {
        var result = await Run();

        Assert.Equal(RemovalStop.None, result.Stop);
        Assert.Equal(4, result.Gone.Count);
        Assert.Empty(result.Left);
        Assert.True(result.SavedKeys);
        Assert.Equal(["export", "export", "recycle", "recycle"], _log.Take(4).Select(line => line.Split(' ')[0]));
        Assert.Contains("delete " + _userKey, _log);
        Assert.Contains("elevated " + _machineKey, _log);
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public async Task WhenABackupFailsNothingIsRemoved()
    {
        _export = false;
        var result = await Run();
        Assert.Equal(RemovalStop.ExportFailed, result.Stop);
        Assert.Empty(result.Gone);
        Assert.Single(_log);
        Assert.True(Directory.Exists(_folder));
    }

    [Fact]
    public async Task WithoutARecycleBinNothingIsRemoved()
    {
        _fate = BinFate.NoBin;
        var result = await Run();
        Assert.Equal(RemovalStop.NoBin, result.Stop);
        Assert.All(_log, line => Assert.StartsWith("export", line));
        Assert.True(Directory.Exists(_folder) && _pc.Registry.Exists(_userKey));
    }

    [Fact]
    public async Task WhatTheBinCannotHoldNeedsItsOwnYes()
    {
        _fate = BinFate.ForGood;
        var result = await Run();
        Assert.Equal(2, result.Left.Count(l => l.Why == KeptBecause.Declined));
        Assert.DoesNotContain(_log, line => line.StartsWith("recycle"));
        Assert.True(Directory.Exists(_folder));

        _log.Clear();
        _forGood = true;
        await Run(_pc.Find(_removed).Items);
        Assert.Equal(2, _log.Count(line => line.StartsWith("ask")));
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public async Task AFolderThatDoesNotGoStopsEverythingAfterIt()
    {
        _recycle = _ => { };
        var result = await Run();
        Assert.Equal(RemovalStop.BinFailed, result.Stop);
        Assert.Empty(result.Gone);
        Assert.Equal(1, result.Left.Count(l => l.Why == KeptBecause.Failed));
        Assert.Equal(3, result.Left.Count(l => l.Why == KeptBecause.NotTried));
        Assert.DoesNotContain(_log, line => line.StartsWith("delete") || line.StartsWith("elevated"));
        Assert.True(_pc.Registry.Exists(_userKey) && _pc.Registry.Exists(_machineKey));
    }

    [Fact]
    public async Task AFolderThatGoesWithTheOneAroundItCountsAsGone()
    {
        var inner = _pc.Folder(@"PF\Paint\Inner");
        var result = await Run(
        [
            new Leftover(_folder, null, Confidence.Low, LeftoverReason.Name),
            new Leftover(inner, null, Confidence.High, LeftoverReason.InstallFolder)
        ]);
        Assert.Equal(2, result.Gone.Count);
        Assert.Empty(result.Left);
    }

    [Fact]
    public async Task HalfDoneTellsWhatIsGoneAndWhatIsNot()
    {
        _elevated = ElevatedResult.Failed;
        var result = await Run();
        Assert.Equal(3, result.Gone.Count);
        var (item, why) = Assert.Single(result.Left);
        Assert.Equal(_machineKey, item.Key);
        Assert.Equal(KeptBecause.Failed, why);
    }

    [Fact]
    public async Task AfterOneNoNoOtherKeyIsAskedAbout()
    {
        var more = _pc.Registry.Add(MadeUpRegistry.Machine(@"SOFTWARE\WOW6432Node\Paint"));
        _elevated = ElevatedResult.Declined;
        var result = await Run();
        Assert.Single(_log, line => line.StartsWith("elevated"));
        Assert.Equal(2, result.Left.Count(l => l.Why == KeptBecause.Declined));
        Assert.True(_pc.Registry.Exists(more));
    }

    [Fact]
    public async Task TheNeverListIsAskedAgainRightBeforeRemoving()
    {
        var ticked = _pc.Find(_removed).Items;
        // Since the scan: another program now lives in one folder, and a junction appeared in the other.
        _pc.Install("new", ("DisplayName", "New"), ("InstallLocation", _folder));
        var outside = _pc.Folder("Outside");
        _pc.Junction(@"Data\Paint\inner", outside);

        var result = await Run(ticked);

        Assert.Equal(2, result.Left.Count(l => l.Why == KeptBecause.NotAllowed));
        Assert.DoesNotContain(_log, line => line.StartsWith("recycle"));
        Assert.True(Directory.Exists(_folder) && Directory.Exists(_second) && Directory.Exists(outside));
    }

    [Fact]
    public async Task AnItemThatNeverPassedIsNotRemovedEvenWhenTicked()
    {
        var common = _pc.Folder(@"PF\Common Files");
        var microsoft = _pc.Registry.Add(MadeUpRegistry.Machine(@"SOFTWARE\Microsoft"));
        var result = await Run(
        [
            new Leftover(common, null, Confidence.High, LeftoverReason.Name),
            new Leftover(_folder + @"\..\Common Files", null, Confidence.High, LeftoverReason.Name),
            new Leftover(microsoft.ToString(), microsoft, Confidence.High, LeftoverReason.Name)
        ]);
        Assert.Equal(3, result.Left.Count);
        Assert.Empty(_log);
    }

    [Fact]
    public async Task AProgramInstalledAgainKeepsEverything()
    {
        var ticked = _pc.Find(_removed).Items;
        _pc.Install("gone", ("DisplayName", "Paint"));
        var result = await Run(ticked);
        Assert.Equal(RemovalStop.StillInstalled, result.Stop);
        Assert.Empty(_log);
    }

    private static Leftover Ticked(string folder) => new(folder, null, Confidence.Low, LeftoverReason.Name);

    private static Leftover Ticked(RegKey key) => new(key.ToString(), key, Confidence.Low, LeftoverReason.Name);

    /// <summary>A recycle stand-in that deletes and then changes the made-up PC, once.</summary>
    private void AfterTheFirstFolder(Action change) => _recycle = path =>
    {
        Directory.Delete(path, true);
        change();
        change = () => { };
    };

    [Fact]
    public async Task AFolderIsCheckedAgainAfterTheOneBeforeItWent()
    {
        AfterTheFirstFolder(() => _pc.Install("new", ("DisplayName", "New"), ("InstallLocation", _second)));
        var result = await Run([Ticked(_folder), Ticked(_second)]);
        var (item, why) = Assert.Single(result.Left);
        Assert.Equal((_second, KeptBecause.NotAllowed), (item.Path, why));
        Assert.True(Directory.Exists(_second));
    }

    [Fact]
    public async Task AProgramInstalledAgainBetweenTwoFoldersKeepsTheRest()
    {
        AfterTheFirstFolder(() => _pc.Install("gone", ("DisplayName", "Paint")));
        var result = await Run([Ticked(_folder), Ticked(_second), Ticked(_userKey)]);
        Assert.Equal(RemovalStop.StillInstalled, result.Stop);
        Assert.Single(result.Gone);
        Assert.True(Directory.Exists(_second) && _pc.Registry.Exists(_userKey));
        Assert.DoesNotContain(_log, line => line.StartsWith("delete"));
    }

    [Fact]
    public async Task WhatIsSaidWhileAnotherFolderIsAskedAboutCountsForTheFirst()
    {
        _fate = BinFate.ForGood;
        _forGood = true;
        var asked = 0;
        _asking = () => { if (++asked == 2) _pc.Install("new", ("DisplayName", "New"), ("InstallLocation", _folder)); };
        var result = await Run([Ticked(_folder), Ticked(_second)]);
        Assert.Equal(_folder, Assert.Single(result.Left).Item.Path);
        Assert.True(Directory.Exists(_folder));
    }

    [Fact]
    public async Task AKeyIsCheckedAgainAfterTheFoldersWent()
    {
        AfterTheFirstFolder(() => _pc.Install("new", ("DisplayName", "Paint")));
        var result = await Run([Ticked(_folder), Ticked(_userKey), Ticked(_machineKey)]);
        Assert.Equal(2, result.Left.Count(l => l.Why == KeptBecause.NotAllowed));
        Assert.DoesNotContain(_log, line => line.StartsWith("delete") || line.StartsWith("elevated"));
    }

    [Fact]
    public async Task AProgramInstalledAgainWhileItsKeyWasSavedKeepsTheKey()
    {
        _exporting = () => _pc.Install("gone", ("DisplayName", "Paint"));
        var result = await Run([Ticked(_userKey)]);
        Assert.Equal(RemovalStop.StillInstalled, result.Stop);
        Assert.True(_pc.Registry.Exists(_userKey));
    }

    [Fact]
    public async Task AKeyWithAPartThatCannotBeOpenedIsNotRemovedAndNothingElseEither()
    {
        var closed = _pc.Registry.Add(_machineKey.Child(@"Settings\Closed"));
        _pc.Registry.Locked.Add(closed);
        var result = await Run([Ticked(_folder), Ticked(_machineKey)]);
        Assert.Equal(RemovalStop.ExportFailed, result.Stop);
        Assert.Empty(_log);
        Assert.True(Directory.Exists(_folder) && _pc.Registry.Exists(closed));
    }

    [Fact]
    public async Task TheBinMustHoldAllTheFoldersOfADriveTogether()
    {
        // Each folder holds 5 bytes; the bin holds 12.
        _fateOf = facts => facts.Size > 12 ? BinFate.ForGood : BinFate.Bin;
        var third = _pc.Folder(@"Roaming\Paint");
        var result = await Run([Ticked(_folder), Ticked(_second), Ticked(third)]);
        Assert.Equal(["ask Paint"], _log.Where(line => line.StartsWith("ask")));
        Assert.Equal(third, Assert.Single(result.Left).Item.Path);
        Assert.Equal(2, result.Gone.Count);
    }

    // ---- The backup and the bin -------------------------------------------------------------------

    private async Task<(bool Saved, ProcessStartInfo Info)> Export(int code, string content)
    {
        ProcessStartInfo? started = null;
        var file = _pc.At(@"Backups\a.reg");
        var saved = await LeftoverRemoval.Export(_machineKey, file, info =>
        {
            started = info;
            File.WriteAllText(file, content, System.Text.Encoding.Unicode);
            return Task.FromResult(code);
        });
        return (saved, started!);
    }

    [Fact]
    public async Task ABackupCountsOnlyWhenTheFileHoldsTheKey()
    {
        const string header = "Windows Registry Editor Version 5.00\r\n\r\n";
        var (saved, info) = await Export(0, header + "[HKEY_LOCAL_MACHINE\\SOFTWARE\\paint]\r\n");
        Assert.True(saved);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "reg.exe"), info.FileName);
        Assert.Equal(["export", @"HKLM\SOFTWARE\Paint", _pc.At(@"Backups\a.reg"), "/y", "/reg:64"], info.ArgumentList);
        Assert.False(info.UseShellExecute);

        Assert.False((await Export(1, header + "[HKEY_LOCAL_MACHINE\\SOFTWARE\\Paint]\r\n")).Saved);
        Assert.False((await Export(0, header)).Saved);
        Assert.False((await Export(0, header + "[HKEY_LOCAL_MACHINE\\SOFTWARE\\Paint Pro]\r\n")).Saved);
        Assert.False((await Export(0, "[HKEY_LOCAL_MACHINE\\SOFTWARE\\Paint]\r\n")).Saved);
        Assert.False(await LeftoverRemoval.Export(_machineKey, _pc.At(@"Backups\none.reg"), _ => Task.FromResult(0)));
    }

    [Fact]
    public void TheBinsSettingsDecideWhereAFolderWouldGo()
    {
        const string volume = "{11111111-2222-3333-4444-555555555555}";
        Assert.Equal((false, (long?)null), LeftoverRemoval.BinSettings(_pc.Registry, volume));
        var key = _pc.Registry.Add(MadeUpRegistry.User(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + volume), ("MaxCapacity", 2));
        Assert.Equal((false, (long?)2 * 1024 * 1024), LeftoverRemoval.BinSettings(_pc.Registry, volume));
        _pc.Registry.Add(key, ("NukeOnDelete", 1));
        Assert.True(LeftoverRemoval.BinSettings(_pc.Registry, volume).Off);
        _pc.Registry.Add(key, ("NukeOnDelete", 0));
        _pc.Registry.Add(MadeUpRegistry.Machine(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer"), ("NoRecycleFiles", 1));
        Assert.True(LeftoverRemoval.BinSettings(_pc.Registry, volume).Off);

        var small = new FolderFacts(10, 100, false, false);
        Assert.Equal(BinFate.Bin, LeftoverRemoval.Fate(small, true, (false, 20)));
        Assert.Equal(BinFate.NoBin, LeftoverRemoval.Fate(small, false, (false, null)));
        Assert.Equal(BinFate.NoBin, LeftoverRemoval.Fate(small, true, (true, null)));
        Assert.Equal(BinFate.ForGood, LeftoverRemoval.Fate(small, true, (false, 5)));
        Assert.Equal(BinFate.ForGood, LeftoverRemoval.Fate(small with { LongestPath = 260 }, true, (false, null)));
    }
}
