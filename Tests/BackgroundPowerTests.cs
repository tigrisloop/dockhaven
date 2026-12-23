using System.Runtime.InteropServices;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class BackgroundPowerTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void TheProgramIsQuietWhenLockedDisplayOffOrBatterySaver(bool paused, bool saver, bool expected) =>
        Assert.Equal(expected, BackgroundPower.ShouldBeEco(paused, saver));

    [StructLayout(LayoutKind.Sequential)]
    private struct ThrottlingState { public uint Version, ControlMask, StateMask; }

    [DllImport("kernel32.dll")] private static extern bool GetThreadInformation(nint thread, int kind, ref ThrottlingState state, int size);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();

    /// <summary>What Windows says the thread is set to; null where it does not answer (Microsoft does not promise that this can be read).</summary>
    private static (uint Control, uint State)? ThreadThrottling()
    {
        var state = new ThrottlingState { Version = 1 };
        return GetThreadInformation(GetCurrentThread(), 3, ref state, Marshal.SizeOf<ThrottlingState>()) ? (state.ControlMask, state.StateMask) : null;
    }

    [Fact]
    public void WindowsAcceptsTheThreadSetting()
    {
        // On a thread of its own, so no pool thread is left in efficiency mode if the second call fails.
        bool on = false, off = false;
        (uint, uint)? eco = null, after = null;
        var thread = new Thread(() =>
        {
            on = BackgroundPower.SetThread(true);
            eco = ThreadThrottling();
            off = BackgroundPower.SetThread(false);
            after = ThreadThrottling();
        });
        thread.Start();
        thread.Join();
        Assert.True(on);
        Assert.True(off);
        if (eco is null || after is null) return;
        Assert.Equal((1u, 1u), eco.Value);
        Assert.Equal((0u, 0u), after.Value); // Windows decides again, as before: not pinned to full speed
    }

    [Fact]
    public async Task BackgroundWorkRunsAndReturnsItsResult()
    {
        var ran = 0;
        await BackgroundPower.Run(() => ran++);
        Assert.Equal(1, ran);
        Assert.Equal(42, await BackgroundPower.Run(() => 6 * 7));
    }

    [Fact]
    public async Task AFailingJobStillPutsThePoolThreadBack()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => BackgroundPower.Run(() => throw new InvalidOperationException()));
        Assert.Equal(7, await BackgroundPower.Run(() => 7));
    }
}
