using System.IO;
using System.Windows.Threading;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>A PC that starts things, made up: no registry, folder or task of this PC is read or written.</summary>
internal sealed class MadeUpStartup : IStartupFolders, IStartupTasks, IStartupApprovals, IDisposable
{
    internal const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string PcRun = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    internal const string PcRun32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    internal const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    internal readonly MadeUpRegistry Registry = new();
    internal readonly List<FolderEntry> UserFolder = [], CommonFolder = [];
    internal readonly List<LogonTask> Tasks = [];
    internal readonly HashSet<string> AdminTasks = [];
    internal readonly List<string> Writes = [];
    internal readonly List<(string Tool, string[] Arguments)> Elevated = [];
    internal ElevatedResult Answer = ElevatedResult.Done;
    internal Exception? WriteFails;
    internal bool TasksFail;
    internal Exception Denied = new UnauthorizedAccessException();
    internal Action DuringQuestion = () => { };
    internal Action AfterRecordRead = () => { }; // the clock is asked between reading the record and saving it

    private readonly string _folder = Directory.CreateTempSubdirectory("dockhaven-f40-").FullName;
    internal string RecordFile => Path.Combine(_folder, "startup-undo.json");

    internal StartupItems Items() => new(Registry, this, this, this, RecordFile,
        () => { AfterRecordRead(); return new DateTime(2026, 5, 4, 3, 2, 1, DateTimeKind.Utc); });
    public void Dispose() => Directory.Delete(_folder, true);

    internal static RegKey Approval(RegRoot root, string leaf) => new(root, Approved + leaf);

    internal byte[]? Bytes(RegRoot root, string leaf, string name) =>
        Registry.Values(Approval(root, leaf)).TryGetValue(name, out var value) ? (byte[])value : null;

    internal void Set(RegKey key, string name, object? value)
    {
        var values = Registry.Values(key).ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
        if (value is null) values.Remove(name);
        else values[name] = value;
        Registry.Add(key, values.Select(v => (v.Key, v.Value)).ToArray());
    }

    public IReadOnlyList<FolderEntry> Read(bool common) => common ? CommonFolder : UserFolder;
    public IReadOnlyList<LogonTask> Read() => TasksFail ? throw new System.Runtime.InteropServices.COMException() : Tasks.ToList();

    public void SetEnabled(string path, bool enabled)
    {
        if (AdminTasks.Contains(path)) throw Denied;
        Writes.Add($"task {path} {enabled}");
        Switch(path, enabled);
    }

    private void Switch(string path, bool enabled)
    {
        var at = Tasks.FindIndex(t => t.Path == path);
        Tasks[at] = Tasks[at] with { Enabled = enabled };
    }

    public void Write(RegKey key, string name, byte[]? value)
    {
        Assert.Equal(RegRoot.User, key.Root);
        if (WriteFails is { } failure) throw failure;
        Writes.Add($"{key}|{name}");
        Set(key, name, value);
    }

    /// <summary>Stands in for the elevated tool: the same list of allowed shapes, then the change on the made-up PC.</summary>
    internal Task<ElevatedResult> Elevate(string tool, IReadOnlyList<string> arguments, Func<bool> stillWanted)
    {
        var args = arguments.ToArray();
        if (ElevatedTool.StartInfo(tool, args) is null) return Task.FromResult(ElevatedResult.Failed);
        DuringQuestion(); // Dockhaven's own question is on the screen
        if (Answer != ElevatedResult.Done) return Task.FromResult(Answer);
        if (!stillWanted()) return Task.FromResult(ElevatedResult.Declined);
        Elevated.Add((tool, args));
        if (tool == "schtasks.exe") Switch(args[2], args[3] == "/ENABLE");
        else Set(new RegKey(RegRoot.Machine, args[1][@"HKLM\".Length..]), args[3], args[0] == "add" ? Convert.FromHexString(args[7]) : null);
        return Task.FromResult(ElevatedResult.Done);
    }
}

public sealed class StartupItemsTests : IDisposable
{
    private readonly MadeUpStartup _pc = new();
    public void Dispose() => _pc.Dispose();

    private static byte[] Hex(string hex) => Convert.FromHexString(hex);
    private const string On = "020000000000000000000000";

    private void UserEntry(string name = "Example App", string? approval = null)
    {
        _pc.Set(new RegKey(RegRoot.User, MadeUpStartup.Run), name, @"""C:\Tools\example.exe"" --tray");
        if (approval is not null) _pc.Set(MadeUpStartup.Approval(RegRoot.User, "Run"), name, Hex(approval));
    }

    private StartupItem Only() => Assert.Single(_pc.Items().Read());
    private Task<ElevatedResult> Turn(bool on) => _pc.Items().SetAsync(Only(), on, _pc.Elevate);
    private byte[]? UserBytes(string name = "Example App") => _pc.Bytes(RegRoot.User, "Run", name);

    [Fact]
    public void EverySourceIsListedWithItsCommandAsText()
    {
        _pc.Set(new RegKey(RegRoot.User, MadeUpStartup.Run), "Mine", @"""C:\Tools\mine.exe"" --tray");
        _pc.Set(new RegKey(RegRoot.Machine, MadeUpStartup.PcRun), "Everyone", @"C:\Tools\all.exe");
        _pc.Set(new RegKey(RegRoot.Machine, MadeUpStartup.PcRun32), "Old", @"C:\Tools\old.exe");
        _pc.UserFolder.Add(new("note.lnk", @"C:\Tools\note.exe", @"C:\Tools\note.exe"));
        _pc.CommonFolder.Add(new("shared.lnk", @"C:\Tools\shared.exe", @"C:\Tools\shared.exe"));
        _pc.Tasks.Add(new(@"\Example\Updater", @"C:\Tools\up.exe /silent", @"C:\Tools\up.exe", true));
        _pc.Tasks.Add(new(@"\Microsoft\Windows\Example\Own", "x", "", true));

        var items = _pc.Items().Read();

        Assert.Equal([StartupSource.UserRun, StartupSource.PcRun, StartupSource.PcRun32, StartupSource.UserFolder, StartupSource.CommonFolder, StartupSource.Task],
            items.OrderBy(i => i.Source).Select(i => i.Source));
        Assert.All(items, item => Assert.Equal(StartupState.On, item.State));
        var mine = items.Single(i => i.Name == "Mine");
        Assert.Equal((@"""C:\Tools\mine.exe"" --tray", @"C:\Tools\mine.exe", false), (mine.Command, mine.File, mine.ForWholePc));
        Assert.Equal([false, true, true, false, true, false], items.OrderBy(i => i.Source).Select(i => i.ForWholePc));
    }

    [Theory]
    [InlineData("020000000000000000000000", "On")]
    [InlineData("060000000000000000000000", "On")]
    [InlineData("030000000100000000000000", "Off")]
    [InlineData("070000000100000000000000", "Off")]
    [InlineData("010000000000000000000000", "Unknown")]
    [InlineData("000000000000000000000000", "Unknown")]
    [InlineData("090000000000000000000000", "Unknown")]
    [InlineData("020100000000000000000000", "Unknown")]
    [InlineData("0200000000000000000000", "Unknown")]
    [InlineData("02000000000000000000000000", "Unknown")]
    public async Task OnlyTheFormsWindowsWritesAreUnderstood(string approval, string state)
    {
        UserEntry(approval: approval);
        var item = Only();
        Assert.Equal(state, item.State.ToString());
        if (state != "Unknown") return;

        Assert.Equal(Convert.ToHexString(Hex(approval)), item.Raw);
        Assert.Equal(ElevatedResult.Failed, await _pc.Items().SetAsync(item, false, _pc.Elevate));
        Assert.Equal(ElevatedResult.Failed, await _pc.Items().SetAsync(item, true, _pc.Elevate));
        Assert.Equal(Hex(approval), UserBytes());
        Assert.Empty(_pc.Writes);
    }

    [Fact]
    public async Task AValueOfAnotherTypeIsLeftAlone()
    {
        UserEntry();
        _pc.Set(MadeUpStartup.Approval(RegRoot.User, "Run"), "Example App", "off");

        Assert.Equal(StartupState.Unknown, Only().State);
        Assert.Equal(ElevatedResult.Failed, await Turn(false));
        Assert.Empty(_pc.Writes);
    }

    [Theory]
    [InlineData(null, "03")]
    [InlineData("020000000000000000000000", "03")]
    [InlineData("060000000000000000000000", "07")]
    public async Task SwitchingOffWritesWhatTaskManagerWritesAndKeepsTheEntry(string? before, string first)
    {
        UserEntry(approval: before);

        Assert.Equal(ElevatedResult.Done, await Turn(false));

        var bytes = UserBytes()!;
        Assert.Equal(first + "000000", Convert.ToHexString(bytes[..4]));
        Assert.Equal(new DateTime(2026, 5, 4, 3, 2, 1, DateTimeKind.Utc), DateTime.FromFileTimeUtc(BitConverter.ToInt64(bytes, 4)));
        Assert.Equal(StartupState.Off, Only().State);
    }

    [Theory]
    [InlineData("030000000100000000000000", "020000000000000000000000")]
    [InlineData("070000000100000000000000", "060000000000000000000000")]
    public async Task SwitchingOnClearsTheTime(string before, string after)
    {
        UserEntry(approval: before);

        Assert.Equal(ElevatedResult.Done, await Turn(true));

        Assert.Equal(Hex(after), UserBytes());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("060000000102030405060708", false)]
    [InlineData("030000000102030405060708", true)]
    public async Task SwitchingBackRestoresTheVeryBytesThatWereThere(string? before, bool first)
    {
        UserEntry(approval: before);

        Assert.Equal(ElevatedResult.Done, await Turn(first));
        Assert.Equal(ElevatedResult.Done, await Turn(!first)); // a new StartupItems each time: the record is on disk

        Assert.Equal(before is null ? null : Hex(before), UserBytes());
    }

    [Fact]
    public async Task AChangeMadeElsewhereBecomesTheStateToReturnTo()
    {
        UserEntry();
        await Turn(false);
        _pc.Set(MadeUpStartup.Approval(RegRoot.User, "Run"), "Example App", Hex("070000000102030405060708"));

        await Turn(true);
        await Turn(false);

        Assert.Equal(Hex("070000000102030405060708"), UserBytes());
    }

    [Fact]
    public async Task AskingForTheStateItIsInWritesNothing()
    {
        UserEntry(approval: On);

        Assert.Equal(ElevatedResult.Done, await Turn(true));

        Assert.Empty(_pc.Writes);
    }

    [Fact]
    public async Task AnEntryThatIsGoneIsNotWritten()
    {
        UserEntry();
        var item = Only();
        _pc.Set(new RegKey(RegRoot.User, MadeUpStartup.Run), "Example App", null);

        Assert.Equal(ElevatedResult.Failed, await _pc.Items().SetAsync(item, false, _pc.Elevate));
        Assert.Empty(_pc.Writes);
    }

    [Fact]
    public async Task ARefusedWriteIsReportedAsFailed()
    {
        UserEntry();
        _pc.WriteFails = new UnauthorizedAccessException();

        Assert.Equal(ElevatedResult.Failed, await Turn(false));
    }

    [Fact]
    public async Task NothingIsWrittenWhenTheOldBytesCannotBeKept()
    {
        UserEntry();
        Directory.CreateDirectory(_pc.RecordFile); // a folder where the record belongs

        Assert.Equal(ElevatedResult.Failed, await Turn(false));
        Assert.Empty(_pc.Writes);
    }

    [Fact]
    public async Task ADamagedRecordIsNotTrusted()
    {
        UserEntry();
        File.WriteAllText(_pc.RecordFile, "not json");

        Assert.Equal(ElevatedResult.Done, await Turn(false));
        Assert.Equal(ElevatedResult.Done, await Turn(true));
        Assert.Null(UserBytes());
    }

    [Theory]
    [InlineData("PcRun", MadeUpStartup.PcRun, "Run")]
    [InlineData("PcRun32", MadeUpStartup.PcRun32, "Run32")]
    [InlineData("CommonFolder", null, "StartupFolder")]
    public async Task EntriesOfTheWholePcGoThroughTheElevatedTool(string source, string? runPath, string leaf)
    {
        const string name = "shared.lnk";
        if (runPath is null) _pc.CommonFolder.Add(new(name, @"C:\Tools\shared.exe", @"C:\Tools\shared.exe"));
        else _pc.Set(new RegKey(RegRoot.Machine, runPath), name, @"C:\Tools\shared.exe");
        Assert.Equal(source, Only().Source.ToString());

        Assert.Equal(ElevatedResult.Done, await Turn(false));

        var (tool, arguments) = Assert.Single(_pc.Elevated);
        Assert.Equal("reg.exe", tool);
        Assert.Equal(["add", @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\" + leaf, "/v", name,
            "/t", "REG_BINARY", "/d", arguments[7], "/f"], arguments, StringComparer.OrdinalIgnoreCase);
        Assert.StartsWith("03000000", arguments[7]);
        Assert.Empty(_pc.Writes);
        Assert.Equal(StartupState.Off, Only().State);

        // There was no value before: switching back removes it again.
        Assert.Equal(ElevatedResult.Done, await Turn(true));
        Assert.Equal("delete", _pc.Elevated[1].Arguments[0]);
        Assert.Null(_pc.Bytes(RegRoot.Machine, leaf, name));
    }

    [Fact]
    public async Task SayingNoToTheElevatedToolChangesNothingAndKeepsTheWayBack()
    {
        _pc.Set(new RegKey(RegRoot.Machine, MadeUpStartup.PcRun), "Everyone", @"C:\Tools\all.exe");
        _pc.Set(MadeUpStartup.Approval(RegRoot.Machine, "Run"), "Everyone", Hex("060000000102030405060708"));
        await Turn(false);
        var off = _pc.Bytes(RegRoot.Machine, "Run", "Everyone");

        _pc.Answer = ElevatedResult.Declined;
        Assert.Equal(ElevatedResult.Declined, await Turn(true));
        Assert.Equal(off, _pc.Bytes(RegRoot.Machine, "Run", "Everyone"));

        _pc.Answer = ElevatedResult.Done;
        await Turn(true);
        Assert.Equal(Hex("060000000102030405060708"), _pc.Bytes(RegRoot.Machine, "Run", "Everyone"));
    }

    [Fact]
    public async Task FolderEntriesOfThisPersonAreSwitchedUnderStartupFolder()
    {
        _pc.UserFolder.Add(new("note.lnk", @"C:\Tools\note.exe", @"C:\Tools\note.exe"));

        Assert.Equal(ElevatedResult.Done, await Turn(false));

        Assert.Equal(3, _pc.Bytes(RegRoot.User, "StartupFolder", "note.lnk")![0]);
        Assert.Single(_pc.UserFolder);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATaskHasItsOwnSwitch(bool admin)
    {
        _pc.Tasks.Add(new(@"\Example\Updater", @"C:\Tools\up.exe", @"C:\Tools\up.exe", true));
        if (admin) _pc.AdminTasks.Add(@"\Example\Updater");

        Assert.Equal(ElevatedResult.Done, await Turn(false));
        Assert.Equal(StartupState.Off, Only().State);
        Assert.Equal(ElevatedResult.Done, await Turn(true));
        Assert.Equal(StartupState.On, Only().State);

        if (admin) Assert.Equal(["/Change", "/TN", @"\Example\Updater", "/DISABLE"], _pc.Elevated[0].Arguments);
        else Assert.Empty(_pc.Elevated);
    }

    [Fact]
    public async Task AccessDeniedAsAComErrorAlsoGoesToTheElevatedTool()
    {
        _pc.Tasks.Add(new(@"\Example\Updater", "x", "", true));
        _pc.AdminTasks.Add(@"\Example\Updater");
        _pc.Denied = new System.Runtime.InteropServices.COMException("denied", unchecked((int)0x80070005));

        Assert.Equal(ElevatedResult.Done, await Turn(false));
        Assert.Equal("schtasks.exe", Assert.Single(_pc.Elevated).Tool);
    }

    [Fact]
    public async Task ARecordThatCannotBeReadStopsTheChange()
    {
        UserEntry("Other");
        await Turn(false); // leaves the record of another entry
        var record = File.ReadAllText(_pc.RecordFile);
        _pc.Set(new RegKey(RegRoot.User, MadeUpStartup.Run), "Other", null);
        UserEntry();
        _pc.Writes.Clear();
        // Held by another program while it is read, free again by the time it would be saved.
        var held = new FileStream(_pc.RecordFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        _pc.AfterRecordRead = held.Dispose;

        var result = await Turn(false);
        held.Dispose();

        Assert.Equal(ElevatedResult.Failed, result);
        Assert.Empty(_pc.Writes);
        Assert.Equal(record, File.ReadAllText(_pc.RecordFile));
    }

    [Theory]
    [InlineData("070000000102030405060708")]
    [InlineData("090000000000000000000000")]
    public async Task AValueThatChangedWhileTheQuestionWasOpenIsNotOverwritten(string elsewhere)
    {
        _pc.Set(new RegKey(RegRoot.Machine, MadeUpStartup.PcRun), "Everyone", @"C:\Tools\all.exe");
        _pc.DuringQuestion = () => _pc.Set(MadeUpStartup.Approval(RegRoot.Machine, "Run"), "Everyone", Hex(elsewhere));

        Assert.Equal(ElevatedResult.Failed, await Turn(false));

        Assert.Empty(_pc.Elevated);
        Assert.Equal(Hex(elsewhere), _pc.Bytes(RegRoot.Machine, "Run", "Everyone"));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void ASwitchedOffSignInTriggerDoesNotCount(bool enabled, int found)
    {
        dynamic trigger = new System.Dynamic.ExpandoObject(), definition = new System.Dynamic.ExpandoObject(), task = new System.Dynamic.ExpandoObject();
        trigger.Type = 9;
        trigger.Enabled = enabled;
        definition.Triggers = new object[] { trigger };
        definition.Actions = Array.Empty<object>();
        task.Path = @"\Example\Updater";
        task.Enabled = true;
        task.Definition = definition;
        var list = new List<LogonTask>();

        WindowsLogonTasks.Add((object)task, list);

        Assert.Equal(found, list.Count);
    }

    /// <summary>Preferences.StartsAtLogin reads this very value, so the Settings switch follows what is done here.</summary>
    [Fact]
    public async Task DockhavensOwnEntryStaysInStepWithItsSetting()
    {
        UserEntry(Preferences.AppName);

        await Turn(false);
        Assert.Equal(1, UserBytes(Preferences.AppName)![0] & 1);

        await Turn(true);
        Assert.Null(UserBytes(Preferences.AppName));
    }

    [Theory]
    [InlineData(@"""C:\Tools\a b.exe"" --x", @"C:\Tools\a b.exe")]
    [InlineData(@"C:\Tools\a b.exe /x", @"C:\Tools\a b.exe")]
    [InlineData(@"a.exe /x", "")]
    [InlineData("", "")]
    public void TheProgramOfACommandIsFoundWithoutStartingIt(string command, string file) =>
        Assert.Equal(file, StartupItems.FileOf(command, _ => true));

    [Theory]
    [InlineData(@"\\other-pc\share\a.exe")]
    [InlineData(@"""//other-pc/share/a.exe"" /x")]
    public void ACommandOnAnotherComputerIsNotLookedAt(string command)
    {
        Assert.Equal("", StartupItems.FileOf(command, _ => throw new InvalidOperationException("looked")));
        Assert.Equal("", StartupItems.PublisherOf(command.Trim('"')));
    }
}

/// <summary>The window is never shown. It works on the made-up PC; no page is opened and nothing is asked of Windows.</summary>
[Collection("UiText")]
public sealed class StartupAppsWindowTests
{
    private static void OnWindow(Action<MadeUpStartup> arrange, Func<MadeUpStartup, StartupAppsWindow, List<string>, Task> test)
    {
        TestApplication.Ensure();
        using var pc = new MadeUpStartup();
        arrange(pc);
        Sta.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            try
            {
                var opened = new List<string>();
                var window = new StartupAppsWindow(pc.Items(), file => file.EndsWith("example.exe", StringComparison.Ordinal) ? "Example Co" : "")
                {
                    OpenTarget = opened.Add, Elevate = pc.Elevate
                };
                Wait(window.Load());
                Wait(test(pc, window, opened));
            }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
    }

    private static void Wait(Task task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
        if (!task.IsCompleted) Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    private static void Entries(MadeUpStartup pc)
    {
        pc.Set(new RegKey(RegRoot.User, MadeUpStartup.Run), "Example App", @"""C:\Tools\example.exe"" --tray");
        pc.Set(new RegKey(RegRoot.Machine, MadeUpStartup.PcRun), "For All", @"C:\Tools\all.exe");
        pc.Set(new RegKey(RegRoot.User, MadeUpStartup.Run), "Strange", @"C:\Tools\odd.exe");
        pc.Set(MadeUpStartup.Approval(RegRoot.User, "Run"), "Strange", Convert.FromHexString("090000000000000000000000"));
        pc.UserFolder.Add(new("note.lnk", @"C:\Tools\note.exe", @"C:\Tools\note.exe"));
    }

    [Fact]
    public void EachRowTellsStatePublisherSourceImpactAndCommand() => OnWindow(Entries, (_, window, _) =>
    {
        Assert.Equal(["Example App", "For All", "note", "Strange"], window.Rows.Select(r => r.Name));
        var mine = window.Rows[0];
        Assert.Equal(@"""C:\Tools\example.exe"" --tray", mine.Command);
        foreach (var part in new[] { UiText.Get("StartupAppsOn"), "Example Co", UiText.Get("StartupAppsRunUser"), UiText.Get("StartupAppsImpact") })
            Assert.Contains(part, mine.Detail);
        Assert.DoesNotContain(UiText.Get("StartupAppsAdmin"), mine.Detail);
        Assert.Contains(UiText.Get("StartupAppsAdmin"), window.Rows[1].Detail);
        Assert.Contains(string.Format(UiText.Get("StartupAppsUnknown"), "090000000000000000000000"), window.Rows[3].Detail);
        return Task.CompletedTask;
    });

    [Fact]
    public void TheSameButtonSwitchesOffAndOnAgain() => OnWindow(Entries, async (pc, window, _) =>
    {
        Assert.False(window.Toggle.IsEnabled);
        window.Select("Example App");
        Assert.Equal(UiText.Get("StartupAppsTurnOff"), window.Toggle.Content);

        await window.ToggleAsync();

        Assert.Equal(UiText.Get("StartupAppsTurnOn"), window.Toggle.Content);
        Assert.Equal(string.Format(UiText.Get("StartupAppsTurnedOff"), "Example App"), window.Status);
        Assert.Equal(1, pc.Bytes(RegRoot.User, "Run", "Example App")![0] & 1);

        await window.ToggleAsync();

        Assert.Equal(string.Format(UiText.Get("StartupAppsTurnedOn"), "Example App"), window.Status);
        Assert.Null(pc.Bytes(RegRoot.User, "Run", "Example App"));
    });

    [Fact]
    public void NoToAdministratorRightsLeavesTheEntryOn() => OnWindow(Entries, async (pc, window, _) =>
    {
        pc.Answer = ElevatedResult.Declined;
        window.Select("For All");

        await window.ToggleAsync();

        Assert.Equal(UiText.Get("StartupAppsDeclined"), window.Status);
        Assert.Equal(UiText.Get("StartupAppsTurnOff"), window.Toggle.Content);
    });

    [Fact]
    public void AFailedChangeIsSaid() => OnWindow(Entries, async (pc, window, _) =>
    {
        pc.WriteFails = new UnauthorizedAccessException();
        window.Select("Example App");

        await window.ToggleAsync();

        Assert.Equal(string.Format(UiText.Get("StartupAppsFailed"), "Example App"), window.Status);
    });

    [Fact]
    public void AnUnknownValueCannotBeSwitched() => OnWindow(Entries, (_, window, _) =>
    {
        window.Select("Strange");

        Assert.False(window.Toggle.IsEnabled);
        Assert.Equal(UiText.Get("StartupAppsUnknownNote"), window.Status);
        return Task.CompletedTask;
    });

    [Fact]
    public void StoreAppsAreLeftToWindowsOwnPage() => OnWindow(Entries, (_, window, opened) =>
    {
        window.StorePage.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));

        Assert.Equal(["ms-settings:startupapps"], opened);
        return Task.CompletedTask;
    });

    /// <summary>The Settings switch, shown again after something else switched Dockhaven's start.</summary>
    [Theory]
    [InlineData(true)] // untouched: follows
    [InlineData(false)] // the person's unsaved change stays
    public void TheSettingsSwitchIsReadAgainUnlessItWasEdited(bool untouched)
    {
        Sta.Run(() =>
        {
            var window = (SettingsWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
            const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            void Set(string field, object value) => typeof(SettingsWindow).GetField(field, hidden)!.SetValue(window, value);
            var toggle = new System.Windows.Controls.CheckBox { IsChecked = true };
            Set("StartupToggle", toggle);
            Set("_startupAvailable", true);
            Set("_startupEnabled", untouched); // false with a ticked box: ticked by the person, not saved yet
            var reread = typeof(SettingsWindow).GetMethod("RereadStartup", hidden)!;

            reread.Invoke(window, [(false, (string?)null)]);

            Assert.Equal(!untouched, toggle.IsChecked);
            Assert.False((bool)typeof(SettingsWindow).GetField("_startupEnabled", hidden)!.GetValue(window)!);
        });
    }

    [Fact]
    public void TasksThatCannotBeReadAreSaidToBeMissing() => OnWindow(pc => pc.TasksFail = true, (_, window, _) =>
    {
        Assert.Equal(UiText.Get("StartupAppsTasksUnread"), window.Status);
        return Task.CompletedTask;
    });
}
