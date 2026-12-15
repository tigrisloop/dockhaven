using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class BrightnessTests
{
    [Fact]
    public async Task OnlyTheFirstAndTheNewestValueAreSentWhileASlowSendRuns()
    {
        var sent = new List<int>();
        var release = new TaskCompletionSource();
        var first = true;
        var sender = new LatestValueSender(async value =>
        {
            lock (sent) sent.Add(value);
            if (first) { first = false; await release.Task; }
            return true;
        });
        sender.Post(10);
        for (var i = 11; i <= 50; i++) sender.Post(i);
        Assert.True(sender.IsBusy);
        release.SetResult();
        Assert.True(SpinWait.SpinUntil(() => !sender.IsBusy, TimeSpan.FromSeconds(5)));
        Assert.Equal([10, 50], sent);
    }

    [Fact]
    public async Task AFailedSendIsReportedAndTheNextOneStillRuns()
    {
        var results = new List<bool>();
        var calls = 0;
        var sender = new LatestValueSender(value =>
        {
            if (Interlocked.Increment(ref calls) == 1) throw new InvalidOperationException("display said no");
            return Task.FromResult(true);
        }, ok => { lock (results) results.Add(ok); });
        sender.Post(5);
        Assert.True(SpinWait.SpinUntil(() => !sender.IsBusy, TimeSpan.FromSeconds(5)));
        sender.Post(6);
        Assert.True(SpinWait.SpinUntil(() => !sender.IsBusy, TimeSpan.FromSeconds(5)));
        await Task.Delay(50);
        Assert.Equal([false, true], results);
    }

    [Fact]
    public void TheWidgetIsKnownAndStartsHidden()
    {
        Assert.Contains(WidgetIds.Brightness, WidgetIds.All);
        Assert.Contains(WidgetIds.Brightness, WidgetIds.Added);
        Assert.Contains(WidgetIds.Brightness, WidgetSettings.Default.Hidden!);
        Assert.DoesNotContain(WidgetIds.Brightness, WidgetSettings.Default.VisibleWidgets);
        // A layout saved before 1.1.8 does not list it: the widget joins the order, and the revision-8 migration hides it.
        Assert.Contains(WidgetIds.Brightness, new WidgetSettings(Hidden: ["clock"]).EffectiveOrder);
    }
}
