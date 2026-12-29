using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Dockhaven.Services.Ai;

namespace Dockhaven.Tests;

/// <summary>Answers each address with the bytes put there, in place of github.com and huggingface.co.</summary>
internal sealed class WhisperServer : HttpMessageHandler
{
    internal readonly Dictionary<string, byte[]> Files = [];
    internal readonly List<string> Asked = [];
    internal TaskCompletionSource? Hold;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var address = request.RequestUri!.AbsoluteUri;
        Asked.Add(address);
        if (Hold is not null) await Hold.Task.WaitAsync(token);
        return Files.TryGetValue(address, out var bytes)
            ? new HttpResponseMessage { Content = new ByteArrayContent(bytes) }
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    internal static byte[] Zip(params (string Name, string Content)[] files)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
            foreach (var (name, content) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
        return memory.ToArray();
    }

    internal WhisperFile Put(string address, byte[] bytes)
    {
        Files[address] = bytes;
        return new(address, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }
}

/// <summary>
/// Local Whisper. Nothing is downloaded: a stand-in answers. No microphone is opened and the program is never started: stand-ins
/// take both.
/// </summary>
public sealed class MarsWhisperTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "DockhavenWhisperTests-" + Guid.NewGuid().ToString("N"));
    private readonly WhisperServer _server = new();

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static readonly byte[] ProgramZip = WhisperServer.Zip(("Release/whisper-cli.exe", "cli"), ("Release/ggml.dll", "dll"), ("Release/../../outside.txt", "no"));

    /// <summary>The microphone and the program, standing in.</summary>
    private sealed class Ear
    {
        internal string? MicError;
        internal (int Code, string Output) Answer = (0, "\n Hello there.\n [BLANK_AUDIO] And   more. \n");
        internal readonly List<ProcessStartInfo> Started = [];
        internal readonly List<string> Recorded = [];
        internal TaskCompletionSource? Busy;

        internal string Sound = "sound"; // what the recording file holds
        internal async Task<string?> Record(string path, Task end, Action listening)
        {
            if (MicError is not null) return MicError;
            File.WriteAllText(path, Sound);
            Recorded.Add(path);
            listening();
            await end;
            return null;
        }

        internal async Task<(int, string)> Run(ProcessStartInfo start, CancellationToken token)
        {
            Assert.True(File.Exists(Path.Combine(start.WorkingDirectory, start.ArgumentList[3])), "the recording is there while the program runs");
            Started.Add(start);
            if (Busy is not null) await Busy.Task.WaitAsync(token);
            return Answer;
        }
    }

    private readonly Ear _ear = new();

    private async Task<LocalWhisper> Installed(TimeSpan? longest = null)
    {
        var whisper = Whisper(longest: longest);
        await whisper.InstallAsync(whisper.Offered[0]);
        return whisper;
    }

    private static Task Done => Task.CompletedTask;

    private LocalWhisper Whisper(byte[]? zip = null, TimeSpan? longest = null)
    {
        var program = _server.Put("https://stand.in/whisper.zip", zip ?? ProgramZip);
        WhisperModel[] models =
        [
            new("small-one", "One", _server.Put("https://stand.in/one.bin", Encoding.UTF8.GetBytes("model one"))),
            new("other", "Two", _server.Put("https://stand.in/two.bin", Encoding.UTF8.GetBytes("model number two")))
        ];
        var whisper = new LocalWhisper(_folder, _server, program, models, _ear.Record, _ear.Run);
        return longest is null ? whisper : new LocalWhisper(_folder, _server, program, models, _ear.Record, _ear.Run) { Longest = longest.Value };
    }

    private string[] Kept() => Directory.Exists(_folder)
        ? Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(_folder, f).Replace('\\', '/')).Order().ToArray()
        : [];

    [Fact]
    public void WhatIsDownloadedIsPinned()
    {
        Assert.Equal("v1.9.2", LocalWhisper.Version);
        Assert.Equal("https://github.com/ggml-org/whisper.cpp/releases/download/v1.9.2/whisper-bin-x64.zip", LocalWhisper.Program.Address);
        Assert.Equal(8_194_445, LocalWhisper.Program.Size);
        Assert.Equal("49dcc16de826f20bd53d44f947a1ae49dfa81f86cad67a64d80820cb192d674a", LocalWhisper.Program.Sha256);
        Assert.Equal(["tiny", "base", "small", "large-v3-turbo-q5_0"], LocalWhisper.Models.Select(m => m.Id));
        Assert.Equal([77_691_713, 147_951_465, 487_601_967, 574_041_195], LocalWhisper.Models.Select(m => m.File.Size));
        foreach (var model in LocalWhisper.Models)
        {
            Assert.Equal($"https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-{model.Id}.bin", model.File.Address);
            Assert.Matches("^[0-9a-f]{64}$", model.File.Sha256);
        }
    }

    [Fact]
    public async Task NothingIsFetchedOrKeptUntilItIsAskedFor()
    {
        var whisper = Whisper();

        Assert.Null(whisper.Installed);
        Assert.Empty(_server.Asked);
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public async Task InstallingFetchesTheProgramAndTheChosenModelAndUnpacksNothingOutside()
    {
        var whisper = Whisper();
        var model = whisper.Offered[0];
        var seen = new List<int>();
        whisper.Changed += () => seen.Add(whisper.Percent);
        Assert.Equal(ProgramZip.Length + model.File.Size, whisper.DownloadSize(model));

        await whisper.InstallAsync(model);

        Assert.Null(whisper.ErrorKey);
        Assert.Equal(model, whisper.Installed);
        Assert.Null(whisper.Installing);
        Assert.Contains(100, seen);
        Assert.Equal(["ggml-small-one.bin", "v1.9.2/ggml.dll", "v1.9.2/outside.txt", "v1.9.2/whisper-cli.exe"], Kept());
    }

    [Fact]
    public async Task AnotherModelReplacesTheOneBeforeAndTheProgramIsNotFetchedAgain()
    {
        var whisper = Whisper();
        await whisper.InstallAsync(whisper.Offered[0]);
        _server.Asked.Clear();
        Assert.Equal(whisper.Offered[1].File.Size, whisper.DownloadSize(whisper.Offered[1]));

        await whisper.InstallAsync(whisper.Offered[1]);

        Assert.Equal(["https://stand.in/two.bin"], _server.Asked);
        Assert.Equal(whisper.Offered[1], whisper.Installed);
        Assert.DoesNotContain("ggml-small-one.bin", Kept());
    }

    [Theory]
    [InlineData("changed")] // same length, other content
    [InlineData("longer")]
    [InlineData("shorter")]
    public async Task AFileThatIsNotThePinnedOneIsNotKept(string how)
    {
        var whisper = Whisper();
        var real = _server.Files["https://stand.in/one.bin"];
        _server.Files["https://stand.in/one.bin"] = how switch
        {
            "changed" => Encoding.UTF8.GetBytes("model onX"),
            "longer" => [.. real, 1],
            _ => real[..^1]
        };

        await whisper.InstallAsync(whisper.Offered[0]);

        Assert.Equal("MarsVoiceBadFile", whisper.ErrorKey);
        Assert.Null(whisper.Installed);
        Assert.DoesNotContain(Kept(), f => f.Contains("ggml-small-one") || f.EndsWith(".part"));
    }

    [Fact]
    public async Task AProgramThatIsNotThePinnedOneIsNeverUnpacked()
    {
        var whisper = Whisper();
        _server.Files["https://stand.in/whisper.zip"] = WhisperServer.Zip(("Release/whisper-cli.exe", "evil"));

        await whisper.InstallAsync(whisper.Offered[0]);

        Assert.Equal("MarsVoiceBadFile", whisper.ErrorKey);
        Assert.Empty(Kept());
        Assert.Single(_server.Asked); // and the model is not fetched after it
    }

    [Fact]
    public async Task AnArchiveWithoutTheProgramIsRefused()
    {
        var whisper = Whisper(WhisperServer.Zip(("Release/readme.txt", "x")));

        await whisper.InstallAsync(whisper.Offered[0]);

        Assert.Equal("MarsVoiceBadFile", whisper.ErrorKey);
        Assert.Null(whisper.Installed);
        Assert.Empty(Kept());
    }

    [Fact]
    public async Task ADownloadThatFailsSaysSoAndCanBeTriedAgain()
    {
        var whisper = Whisper();
        var model = _server.Files["https://stand.in/one.bin"];
        _server.Files.Remove("https://stand.in/one.bin");

        await whisper.InstallAsync(whisper.Offered[0]);
        Assert.Equal("MarsVoiceDownloadFailed", whisper.ErrorKey);
        Assert.Null(whisper.Installed);

        _server.Files["https://stand.in/one.bin"] = model;
        await whisper.InstallAsync(whisper.Offered[0]);
        Assert.Null(whisper.ErrorKey);
        Assert.Equal(whisper.Offered[0], whisper.Installed);
    }

    [Fact]
    public async Task ADownloadCanBeStoppedAndASecondOneDoesNotStartBesideIt()
    {
        var whisper = Whisper();
        _server.Hold = new();

        var install = whisper.InstallAsync(whisper.Offered[0]);
        await whisper.InstallAsync(whisper.Offered[1]);
        Assert.Equal(whisper.Offered[0], whisper.Installing);
        Assert.False(whisper.Remove()); // not while it is being written
        Assert.Single(_server.Asked);

        whisper.CancelInstall();
        await install;

        Assert.Null(whisper.ErrorKey);
        Assert.Null(whisper.Installing);
        Assert.Empty(Kept());
    }

    [Fact]
    public async Task RemovingDeletesEverythingThatWasFetched()
    {
        var whisper = Whisper();
        await whisper.InstallAsync(whisper.Offered[0]);

        Assert.True(whisper.Remove());

        Assert.Null(whisper.Installed);
        Assert.False(Directory.Exists(_folder));
        Assert.True(whisper.Remove()); // nothing there is fine too
    }

    [Fact]
    public async Task WhatWasSaidComesBackAsOneLineAndTheRecordingIsDeleted()
    {
        var whisper = await Installed();
        var states = new List<string>();

        var heard = await whisper.HearAsync(Done, states.Add, CancellationToken.None);

        Assert.Equal(("Hello there. And more.", (string?)null), heard);
        Assert.Equal(["MarsListening", "MarsWriting"], states);
        var start = Assert.Single(_ear.Started);
        Assert.Equal(Path.Combine(_folder, "v1.9.2", "whisper-cli.exe"), start.FileName);
        // Names beside the program, not full paths: it reads its arguments in the code page of the PC.
        Assert.Equal(_folder, start.WorkingDirectory);
        var recording = Path.GetFileName(Assert.Single(_ear.Recorded));
        Assert.Equal(["-m", "ggml-small-one.bin", "-f", recording, "-l", "auto", "-nt", "-np", "-sns"], start.ArgumentList);
        Assert.False(start.UseShellExecute);
        Assert.True(start.CreateNoWindow);
        Assert.False(File.Exists(_ear.Recorded[0]));
    }

    [Fact]
    public async Task ItRecordsUntilItIsToldToStopAndNeverLongerThanTheLimit()
    {
        var whisper = await Installed();
        var stop = new TaskCompletionSource();

        var heard = whisper.HearAsync(stop.Task, _ => { }, CancellationToken.None);
        Assert.False(heard.IsCompleted);
        Assert.Empty(_ear.Started);
        stop.SetResult();
        Assert.Null((await heard).ErrorKey);

        Assert.Equal(TimeSpan.FromSeconds(60), whisper.Longest);
        var short_ = await Installed(TimeSpan.FromMilliseconds(50));
        Assert.Null((await short_.HearAsync(new TaskCompletionSource().Task, _ => { }, CancellationToken.None)).ErrorKey);
    }

    [Theory]
    [InlineData(0, "  \n [BLANK_AUDIO]\n", "MarsVoiceNothing")]
    [InlineData(1, "Hello", "MarsVoiceFailed")]
    [InlineData(unchecked((int)0xC0000135), "", "MarsVoiceNoRuntime")] // a DLL of Visual C++ is missing
    public async Task WhatWentWrongIsSaid(int code, string output, string error)
    {
        var whisper = await Installed();
        _ear.Answer = (code, output);

        Assert.Equal(("", (string?)error), await whisper.HearAsync(Done, _ => { }, CancellationToken.None));
        Assert.False(File.Exists(_ear.Recorded[0]));
    }

    [Fact]
    public async Task ABlockedMicrophoneIsSaidAndNothingRuns()
    {
        var whisper = await Installed();
        _ear.MicError = "MarsMicDenied";

        Assert.Equal(("", (string?)"MarsMicDenied"), await whisper.HearAsync(Done, _ => { }, CancellationToken.None));
        Assert.Empty(_ear.Started);
    }

    [Fact]
    public async Task ClosingDropsTheRecordingAndRunsNothingMore()
    {
        var whisper = await Installed();
        var close = new CancellationTokenSource();

        var heard = whisper.HearAsync(new TaskCompletionSource().Task, _ => { }, close.Token);
        close.Cancel();

        Assert.Equal(("", (string?)null), await heard);
        Assert.Empty(_ear.Started);
        Assert.False(File.Exists(_ear.Recorded[0]));

        close = new();
        _ear.Busy = new();
        heard = whisper.HearAsync(Done, _ => { }, close.Token);
        close.Cancel();
        Assert.Equal(("", (string?)null), await heard);
        Assert.False(File.Exists(_ear.Recorded[1]));
    }


    /// <summary>Closed or locked while the file is made: the microphone does not start.</summary>
    [Fact]
    public async Task ARecordingEndedWhileItsFileIsMadeNeverStarts()
    {
        var end = new TaskCompletionSource();
        var done = new List<string>();

        await LocalWhisper.CaptureAsync(() => Task.CompletedTask,
            () => { end.SetResult(); return Task.FromResult(0); },
            _ => { done.Add("start"); return Task.CompletedTask; },
            () => { done.Add("stop"); return Task.CompletedTask; },
            end.Task, () => done.Add("listening"));

        Assert.Empty(done);
    }
    /// <summary>Stopped while the file was made: it is there with nothing in it, and there is nothing to write down.</summary>
    [Fact]
    public async Task AnEmptyRecordingRunsNothing()
    {
        var whisper = await Installed();
        _ear.Sound = "";

        Assert.Equal(("", (string?)"MarsVoiceNothing"), await whisper.HearAsync(Done, _ => { }, CancellationToken.None));

        Assert.Empty(_ear.Started);
    }

    [Fact]
    public async Task WithoutTheDownloadTheMicrophoneIsNotOpened()
    {
        var whisper = Whisper();

        Assert.Equal(("", (string?)"MarsVoiceFailed"), await whisper.HearAsync(Done, _ => { }, CancellationToken.None));
        Assert.Empty(_ear.Recorded);
    }

    [Fact]
    public async Task ARecordingLeftFromACrashIsDeletedAtTheNextOne()
    {
        var whisper = await Installed();
        var left = Path.Combine(_folder, "voice-old.wav");
        File.WriteAllText(left, "sound");

        await whisper.HearAsync(Done, _ => { }, CancellationToken.None);

        Assert.False(File.Exists(left));
    }

    [Fact]
    public async Task ARecordingThatWasLeftIsDeletedWithoutANewOne()
    {
        var whisper = await Installed();
        var left = Path.Combine(_folder, "voice-old.wav");
        File.WriteAllText(left, "sound");

        whisper.DeleteRecordings();

        Assert.False(File.Exists(left));
        Assert.NotNull(whisper.Installed); // and nothing else
    }

    /// <summary>The dock calls it when it starts (a crash or a kill left one) and when it ends.</summary>
    [Theory]
    [InlineData("App.xaml.cs", "_ = Task.Run(Services.Ai.LocalWhisper.Shared.DeleteRecordings);")]
    [InlineData("App.xaml.cs", "if (Exits is not null) Services.Ai.LocalWhisper.Shared.DeleteRecordings();")]
    public void TheDockDeletesLeftRecordingsAtItsStartAndEnd(string file, string call)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "App.xaml.cs"))) folder = folder.Parent!;

        Assert.Contains(call, File.ReadAllText(Path.Combine(folder.FullName, file)));
    }

    [Fact]
    public async Task WhatADownloadLeftCanBeRemovedAndTheNextOneClearsIt()
    {
        var whisper = Whisper();
        Assert.False(whisper.HasFiles);
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "ggml-other.bin.part"), "half of it");
        File.WriteAllText(Path.Combine(_folder, "program.zip"), "not unpacked");
        Assert.True(whisper.HasFiles);
        Assert.Null(whisper.Installed);

        await whisper.InstallAsync(whisper.Offered[0]);

        Assert.DoesNotContain("ggml-other.bin.part", Kept());
        Assert.DoesNotContain("program.zip", Kept());
        Assert.True(whisper.Remove());
        Assert.False(whisper.HasFiles);
    }

    /// <summary>Closing the job is what Windows does when the dock's process ends, however it ends.</summary>
    [Fact]
    public async Task TheProgramEndsWhenTheDockDoes()
    {
        var job = new KillOnCloseJob();
        var clock = Stopwatch.StartNew();
        var running = LocalWhisper.RunAsync(Command("ping.exe", "-n", "30", "127.0.0.1"), CancellationToken.None, job);
        await Task.Delay(300);
        Assert.False(running.IsCompleted);

        job.Dispose();
        await running;

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), clock.Elapsed.ToString());
    }

    [Fact]
    public void TheRecordingIsWhatWhisperReads()
    {
        var profile = LocalWhisper.Profile();

        Assert.Equal("Wave", profile.Container.Subtype, ignoreCase: true);
        Assert.Equal("PCM", profile.Audio.Subtype, ignoreCase: true);
        Assert.Equal((16000u, 1u, 16u), (profile.Audio.SampleRate, profile.Audio.ChannelCount, profile.Audio.BitsPerSample));
    }

    // The real runner, with programs of Windows standing in for the one that is downloaded.
    private static ProcessStartInfo Command(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, program))
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    [Fact]
    public async Task TheProgramsOutputAndExitCodeAreRead()
    {
        var (code, output) = await LocalWhisper.RunAsync(Command("cmd.exe", "/c", "echo hello& exit /b 3"), CancellationToken.None);

        Assert.Equal((3, "hello"), (code, output.Trim()));
    }

    [Fact]
    public async Task AProgramThatIsCancelledIsEnded()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        var clock = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => LocalWhisper.RunAsync(Command("ping.exe", "-n", "30", "127.0.0.1"), stop.Token));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20));
    }
}
