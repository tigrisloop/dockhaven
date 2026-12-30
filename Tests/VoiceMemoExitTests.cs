using System.IO;
using System.Reflection;
using System.Windows.Threading;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

/// <summary>A recording and the end of the program. The "recording" is a stand-in: no microphone is opened.</summary>
public class VoiceMemoExitTests
{
    /// <summary>Saves like the real one: it takes a moment, and continues wherever the await finds its way back to.</summary>
    private static Func<Task<string?>> Slow(Action written) => async () =>
    {
        await Task.Delay(200);
        written();
        return "memo.m4a";
    };

    /// <summary>A thread like the dock's: what is awaited here comes back through its message queue.</summary>
    private static void OnUiThread(Action body) => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        body();
    });

    [Fact]
    public void SavingOnTheUiThreadFinishesInsteadOfWaitingForItself() => OnUiThread(() =>
    {
        var recorder = new VoiceRecorder();
        var written = false;
        recorder.Began(DateTime.Now, Slow(() => written = true));
        var context = SynchronizationContext.Current;

        Assert.True(recorder.SaveNow(TimeSpan.FromSeconds(10)));

        Assert.True(written);
        Assert.Equal("memo.m4a", recorder.LastPath);
        Assert.Same(context, SynchronizationContext.Current);
    });

    [Fact]
    public void ARecordingIsUnsavedUntilItsFileIsWritten()
    {
        var recorder = new VoiceRecorder();
        var file = new TaskCompletionSource<string?>();
        recorder.Began(DateTime.Now, () => file.Task);
        Assert.True(VoiceRecorder.Unsaved);      // recording

        var saving = recorder.StopAsync();
        Assert.True(VoiceRecorder.Unsaved);      // still being written
        Assert.False(recorder.SaveNow(TimeSpan.FromMilliseconds(100))); // and an exit does not wait forever

        file.SetResult("memo.m4a");
        Assert.True(recorder.SaveNow(TimeSpan.FromSeconds(10)));
        Assert.True(saving.IsCompleted);
        Assert.False(VoiceRecorder.Unsaved);
    }

    [Fact]
    public void AnExitSavesTheRunningRecordingFirst() => OnUiThread(() =>
    {
        var written = false;
        new VoiceRecorder().Began(DateTime.Now, Slow(() => written = true));

        VoiceRecorder.SaveBeforeExit(TimeSpan.FromSeconds(10));

        Assert.True(written);
        Assert.False(VoiceRecorder.Unsaved);
    });

    [Fact]
    public void AStuckSaveIsWaitedForOnlyOncePerExit()
    {
        var recorder = new VoiceRecorder();
        var file = new TaskCompletionSource<string?>();
        recorder.Began(DateTime.Now, () => file.Task);
        recorder.SaveOnExit(TimeSpan.FromMilliseconds(50));

        var again = System.Diagnostics.Stopwatch.StartNew();
        recorder.SaveOnExit(TimeSpan.FromSeconds(20));
        Assert.True(again.Elapsed < TimeSpan.FromSeconds(5));
        file.SetResult(null);
    }

    /// <summary>A .wav is saved on the thread that asks: at a session end the clean-up that runs beside a save goes first.</summary>
    [Fact]
    public void ASessionEndDoesTheRestBeforeItSavesAWavRecording()
    {
        var recorder = new VoiceRecorder();
        var order = new List<string>();
        recorder.Began(DateTime.Now, () => { order.Add("saved"); return Task.FromResult<string?>("memo.wav"); });
        typeof(VoiceRecorder).GetField("_mci", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(recorder, true);

        recorder.SaveOnExit(TimeSpan.FromSeconds(3), () => order.Add("the rest"));

        Assert.Equal(["the rest", "saved"], order);
    }

    [Fact]
    public void ClosingTheDockWaitsForTheRecordingToBeSaved() => OnUiThread(() =>
    {
        TestApplication.Ensure();
        var widget = new VoiceMemoWidget();
        var recorder = (VoiceRecorder)typeof(VoiceMemoWidget).GetField("_recorder", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(widget)!;
        var written = false;
        recorder.Began(DateTime.Now, Slow(() => written = true));

        widget.Dispose();

        Assert.True(written);
    });
}
