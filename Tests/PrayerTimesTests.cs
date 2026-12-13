using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Net.Http;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>
/// Dockhaven does not calculate prayer times: it asks Aladhan and reads the reply. These tests cover that reading and the method table.
/// Fixtures are real Aladhan replies for Baghdad (33.3152 N, 44.3661 E, Asia/Baghdad), 15 March 2026, standard Asr, fetched 2026-12-11:
///   https://api.aladhan.com/v1/timings/15-03-2026?latitude=33.3152&amp;longitude=44.3661&amp;method=3&amp;school=0   (Muslim World League)
///   https://api.aladhan.com/v1/timings/15-03-2026?latitude=33.3152&amp;longitude=44.3661&amp;method=0&amp;school=0   (Shia, Leva Institute, Qum)
/// </summary>
public class PrayerTimesTests
{
    private const string MuslimWorldLeague = """
        {"code":200,"status":"OK","data":{"timings":{"Fajr":"04:51","Sunrise":"06:13","Dhuhr":"12:11","Asr":"15:35","Sunset":"18:10","Maghrib":"18:10","Isha":"19:28","Imsak":"04:41","Midnight":"00:12","Firstthird":"22:11","Lastthird":"02:12"},"meta":{"method":{"id":3}}}}
        """;

    private const string ShiaLeva = """
        {"code":200,"status":"OK","data":{"timings":{"Fajr":"05:01","Sunrise":"06:13","Dhuhr":"12:11","Asr":"15:35","Sunset":"18:10","Maghrib":"18:25","Isha":"19:13","Imsak":"04:51","Midnight":"00:12","Firstthird":"22:11","Lastthird":"02:12"},"meta":{"method":{"id":0}}}}
        """;

    [Fact]
    public void ParsesMuslimWorldLeague()
    {
        var times = PrayerTimes.ParseTimings(MuslimWorldLeague);
        Assert.Equal(PrayerTimes.Fields.Length, times.Count);
        Assert.Equal(new TimeSpan(4, 51, 0), times["Fajr"]);
        Assert.Equal(new TimeSpan(6, 13, 0), times["Sunrise"]);
        Assert.Equal(new TimeSpan(12, 11, 0), times["Dhuhr"]);
        Assert.Equal(new TimeSpan(15, 35, 0), times["Asr"]);
        Assert.Equal(new TimeSpan(18, 10, 0), times["Maghrib"]);
        Assert.Equal(new TimeSpan(19, 28, 0), times["Isha"]);
        Assert.Equal(new TimeSpan(0, 12, 0), times["Midnight"]);
    }

    [Fact]
    public void ParsesShiaLeva()
    {
        var times = PrayerTimes.ParseTimings(ShiaLeva);
        Assert.Equal(new TimeSpan(5, 1, 0), times["Fajr"]);
        Assert.Equal(new TimeSpan(18, 25, 0), times["Maghrib"]);   // the Shia method waits for the red glow to go
        Assert.Equal(new TimeSpan(19, 13, 0), times["Isha"]);
    }

    [Fact]
    public void MethodsDifferWhereTheyShould()
    {
        var sunni = PrayerTimes.ParseTimings(MuslimWorldLeague);
        var shia = PrayerTimes.ParseTimings(ShiaLeva);
        Assert.Equal(sunni["Dhuhr"], shia["Dhuhr"]);
        Assert.True(shia["Maghrib"] > sunni["Maghrib"]);
        Assert.True(shia["Fajr"] > sunni["Fajr"]);
    }

    [Fact]
    public void IgnoresTheUtcOffsetSuffix()
    {
        // Aladhan can answer "04:35 (+03)" when a time zone is asked for.
        var json = MuslimWorldLeague.Replace("\"Fajr\":\"04:51\"", "\"Fajr\":\"04:35 (+03)\"");
        Assert.Equal(new TimeSpan(4, 35, 0), PrayerTimes.ParseTimings(json)["Fajr"]);
    }

    [Fact]
    public void MissingFieldThrows()
    {
        var json = MuslimWorldLeague.Replace("\"Isha\":\"19:28\",", "");
        Assert.Throws<KeyNotFoundException>(() => PrayerTimes.ParseTimings(json));
    }

    [Fact]
    public void MethodTableIsConsistent()
    {
        Assert.Equal(PrayerTimes.Methods.Length, PrayerTimes.Methods.Select(m => m.Id).Distinct().Count());
        Assert.All(PrayerTimes.Methods, m =>
        {
            Assert.False(string.IsNullOrWhiteSpace(m.English));
            Assert.False(string.IsNullOrWhiteSpace(m.Arabic));
        });
        Assert.Equal([0, 7], PrayerTimes.Methods.Where(m => m.Shia).Select(m => m.Id));
        Assert.Equal([3, 4, 5, 2, 1], PrayerTimes.Methods.Where(m => !m.Shia).Select(m => m.Id));
    }

    [Theory]
    [InlineData(0, false, "Shia Ithna-Ashari (Leva Institute, Qum)")]
    [InlineData(3, false, "Sunni - Muslim World League")]
    [InlineData(3, true, "سني - رابطة العالم الإسلامي")]
    [InlineData(999, false, "")]
    public void MethodName(int id, bool arabic, string expected) => Assert.Equal(expected, PrayerTimes.MethodName(id, arabic));

    [Theory]
    [InlineData(0, 15)]
    [InlineData(1, 60)]
    [InlineData(2, 300)]
    [InlineData(3, 900)]
    [InlineData(4, 900)]
    [InlineData(30, 900)]
    public void RetryDelayCapsAtFifteenMinutes(int attempt, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), PrayerSchedule.NextRetryDelay(attempt));

    [Fact]
    public void ScheduleKeyTrimsInputsAndDistinguishesDatesAndLocations()
    {
        var day = new DateTime(2026, 3, 15);
        var key = PrayerSchedule.KeyFor(day, " بغداد ", " Iraq ", " coordinates ");
        Assert.Equal($"20260315|بغداد|Iraq|{PrayerTimes.Method}|{PrayerTimes.Hanafi}|coordinates", key);
        Assert.NotEqual(key, PrayerSchedule.KeyFor(day.AddDays(1), "بغداد", "Iraq", "coordinates"));
        Assert.NotEqual(key, PrayerSchedule.KeyFor(day, "بغداد", "Iraq", "other coordinates"));
        Assert.NotEqual(PrayerSchedule.KeyFor(day, "City|District", "Country", ""),
            PrayerSchedule.KeyFor(day, "City", "District|Country", ""));
    }

    [Fact]
    public void ScheduleKeyKeepsItsGregorianDayAndEscapesLiteralPercentSequences()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var day = new DateTime(2026, 3, 15, 23, 59, 0);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
            var key = PrayerSchedule.KeyFor(day, " A|B ", " C%7C ", " D|E ");
            Assert.Equal($"20260315|A%7CB|C%257C|{PrayerTimes.Method}|{PrayerTimes.Hanafi}|D%7CE", key);
            Assert.Equal(key, PrayerSchedule.KeyFor(day.Date, "A|B", "C%7C", "D|E"));
            Assert.NotEqual(key, PrayerSchedule.KeyFor(day, "A%7CB", "C%7C", "D|E"));
        }
        finally { CultureInfo.CurrentCulture = originalCulture; }
    }

    [Fact]
    public void LocationKeyDistinguishesCoordinateChangesWithTheSameDisplayName()
    {
        var day = new DateTime(2026, 3, 15);
        var place = new CityResult("Baghdad", null, "Iraq", "IQ", 33.3152, 44.3661);
        var other = place with { Longitude = 44.4 };
        var location = PrayerSchedule.LocationKey(place);

        Assert.Equal("", PrayerSchedule.LocationKey(null));
        Assert.NotEmpty(location);
        Assert.Equal(location, PrayerSchedule.LocationKey(place with { }));
        Assert.NotEqual(location, PrayerSchedule.LocationKey(other));
        Assert.NotEqual(PrayerSchedule.KeyFor(day, place.Name, place.Country, location),
            PrayerSchedule.KeyFor(day, other.Name, other.Country, PrayerSchedule.LocationKey(other)));
    }

    [Fact]
    public void LegacyCacheWithoutPlaceStillMatchesAndReadsPrayerTimes()
    {
        const string json = """
            {
              "Key": "20260315|Baghdad|Iraq|0|False|",
              "TimeZone": "Arabic Standard Time",
              "SavedUtc": "2026-03-15T00:00:00+00:00",
              "Times": {
                "Fajr": "05:01:00", "Sunrise": "06:13:00", "Dhuhr": "12:11:00",
                "Asr": "15:35:00", "Maghrib": "18:25:00", "Isha": "19:13:00", "Midnight": "00:12:00"
              }
            }
            """;
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "prayer-cache.json");
            File.WriteAllText(path, json);
            using var file = File.OpenRead(path);
            var cache = Assert.IsType<PrayerSchedule.CachedSchedule>(
                JsonSerializer.Deserialize<PrayerSchedule.CachedSchedule>(file));

            Assert.Null(cache.Place);
            Assert.True(cache.Matches("20260315|Baghdad|Iraq|0|False|", "Arabic Standard Time", new DateTime(2026, 3, 15)));
            Assert.Equal(new TimeSpan(18, 25, 0), cache.Times["Maghrib"]);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void CacheRequiresMatchingDayLocationTimeZoneAndCompleteTimes()
    {
        var day = new DateTime(2026, 3, 15);
        var key = PrayerSchedule.KeyFor(day, "Baghdad", "Iraq", "");
        var times = PrayerTimes.ParseTimings(ShiaLeva);
        var cached = new PrayerSchedule.CachedSchedule(key, "Arabic Standard Time", DateTimeOffset.UtcNow, times);

        Assert.True(cached.Matches(key, "Arabic Standard Time", day));
        Assert.False(cached.Matches(key, "Arabic Standard Time", day.AddDays(1)));
        Assert.False(cached.Matches(key, "UTC", day));
        Assert.False(cached.Matches(PrayerSchedule.KeyFor(day, "Amarah", "Iraq", ""), "Arabic Standard Time", day));
        times.Remove("Sunrise");
        Assert.False(cached.Matches(key, "Arabic Standard Time", day));
    }

    [Fact]
    public void SelectedCoordinatesUseTheCountryCodeForLocalizedNames()
    {
        var baghdad = new CityResult("بغداد", null, "العراق", "IQ", 33.3152, 44.3661);
        Assert.True(PrayerSchedule.MatchesPlace(baghdad, "بغداد", "Iraq"));
        Assert.True(PrayerSchedule.MatchesPlace(baghdad, "بغداد", "IQ"));
        Assert.False(PrayerSchedule.MatchesPlace(baghdad, "بغداد", "Iran"));
        Assert.False(PrayerSchedule.MatchesPlace(baghdad, "العمارة", "Iraq"));
    }

    [Fact]
    public void ReminderAnnouncesAdvanceAndAtTimeOncePerPrayerDay()
    {
        var announced = new HashSet<string>();
        var day = new DateTime(2026, 3, 15);
        Assert.True(PrayerReminder.MarkAnnounced(announced, day, "Maghrib", atTime: false));
        Assert.False(PrayerReminder.MarkAnnounced(announced, day, "Maghrib", atTime: false));
        Assert.True(PrayerReminder.MarkAnnounced(announced, day, "Maghrib", atTime: true));
        Assert.False(PrayerReminder.MarkAnnounced(announced, day, "Maghrib", atTime: true));
        Assert.True(PrayerReminder.MarkAnnounced(announced, day.AddDays(1), "Maghrib", atTime: true));
    }

    [Fact]
    public void ReminderKeepsDifferentPrayersSeparateAcrossRepeatedTicks()
    {
        var announced = new HashSet<string>();
        var day = new DateTime(2026, 3, 15);
        Assert.True(PrayerReminder.MarkAnnounced(announced, day.AddHours(17), "Maghrib", atTime: true));
        Assert.True(PrayerReminder.MarkAnnounced(announced, day.AddHours(19), "Isha", atTime: true));
        Assert.False(PrayerReminder.MarkAnnounced(announced, day.AddHours(20), "Maghrib", atTime: true));
        Assert.False(PrayerReminder.MarkAnnounced(announced, day.AddHours(20), "Isha", atTime: true));
    }

    [Fact]
    public void ReminderSkipsSelectedPrayersAndDropsAlertsOverTwoMinutesLate()
    {
        var day = new DateTime(2026, 3, 15);
        var at = day.AddHours(17);
        var times = new Dictionary<string, TimeSpan> { ["Maghrib"] = at.TimeOfDay };
        Assert.Single(PrayerReminder.Due(times, day, day, at.AddSeconds(119), 10));
        Assert.Empty(PrayerReminder.Due(times, day, day, at.AddSeconds(121), 10));
        Assert.Empty(PrayerReminder.Due(times, day, day, at, 10, PrayerReminder.Skipped("Maghrib")));
    }

    [Fact]
    public Task CancelingOneWaiterLeavesTheSharedFetchRunning() => OnDispatcherAsync(async () =>
    {
        var key = PrayerSchedule.KeyFor(DateTime.Today, "Baghdad", "Iraq", "");
        using var first = PrayerSchedule.Watch(key, () => true, () => { });
        using var second = PrayerSchedule.Watch(key, () => true, () => { });
        using var cancel = new CancellationTokenSource();
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var result = new TaskCompletionSource<Dictionary<string, TimeSpan>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = PrayerSchedule.GetAsync(key, token =>
        {
            started.SetResult(token);
            return result.Task;
        }, cancel.Token);
        var shared = PrayerSchedule.GetAsync(key, _ => throw new Exception("Duplicate fetch."), CancellationToken.None);
        var fetchToken = await started.Task;

        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        Assert.False(fetchToken.IsCancellationRequested);
        var times = PrayerTimes.ParseTimings(ShiaLeva);
        result.SetResult(times);
        Assert.Same(times, await shared);
        Assert.Same(times, PrayerSchedule.TryGetCached(key)?.Times);
    });

    [Fact]
    public Task ReconnectBurstRetriesOnceAndPublishesOnTheDispatcher() => OnDispatcherAsync(async () =>
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var key = PrayerSchedule.KeyFor(DateTime.Today, "Baghdad", "Iraq", "");
        using var subscription = PrayerSchedule.Watch(key, () => true, () => { });
        var refreshed = new TaskCompletionSource<(string Key, bool OnDispatcher)>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnRefresh(string refreshedKey) => refreshed.TrySetResult((refreshedKey, dispatcher.CheckAccess()));
        PrayerSchedule.Refreshed += OnRefresh;
        try
        {
            var attempts = 0;
            await Assert.ThrowsAsync<HttpRequestException>(() => PrayerSchedule.GetAsync(key, _ =>
            {
                if (++attempts == 1) throw new HttpRequestException("Offline");
                return Task.FromResult(PrayerTimes.ParseTimings(ShiaLeva));
            }, CancellationToken.None));

            for (var i = 0; i < 3; i++) PrayerSchedule.QueueWake();
            Assert.Equal((key, true), await refreshed.Task);
            Assert.Equal(2, attempts);
            Assert.NotNull(PrayerSchedule.TryGetCached(key));
        }
        finally { PrayerSchedule.Refreshed -= OnRefresh; }
    });

    [Fact]
    public Task AReplyFromThePriorLocationIsDiscarded() => OnDispatcherAsync(async () =>
    {
        var oldKey = PrayerSchedule.KeyFor(DateTime.Today, "Baghdad", "Iraq", "");
        var newKey = PrayerSchedule.KeyFor(DateTime.Today, "Amarah", "Iraq", "");
        var activeKey = oldKey;
        using var oldSubscription = PrayerSchedule.Watch(oldKey, () => activeKey == oldKey, () => { });
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var result = new TaskCompletionSource<Dictionary<string, TimeSpan>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = PrayerSchedule.GetAsync(oldKey, _ =>
        {
            started.SetResult();
            return result.Task;
        }, CancellationToken.None);
        await started.Task;
        activeKey = newKey;

        using var newSubscription = PrayerSchedule.Watch(newKey, () => activeKey == newKey, () => { });
        var times = PrayerTimes.ParseTimings(MuslimWorldLeague);
        await PrayerSchedule.GetAsync(newKey, _ => Task.FromResult(times), CancellationToken.None);
        result.SetResult(PrayerTimes.ParseTimings(ShiaLeva));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Null(PrayerSchedule.TryGetCached(oldKey));
        Assert.Same(times, PrayerSchedule.TryGetCached(newKey)?.Times);
    });

    [Fact]
    public Task LeavingTheLastSubscriptionCancelsTheActiveRequest() => OnDispatcherAsync(async () =>
    {
        var key = PrayerSchedule.KeyFor(DateTime.Today, "Baghdad", "Iraq", "");
        using var subscription = PrayerSchedule.Watch(key, () => true, () => { });
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = PrayerSchedule.GetAsync(key, async token =>
        {
            started.SetResult(token);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return PrayerTimes.ParseTimings(ShiaLeva);
        }, CancellationToken.None);
        var fetchToken = await started.Task;

        subscription.Dispose();

        Assert.True(fetchToken.IsCancellationRequested);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Null(PrayerSchedule.TryGetCached(key));
    });

    private static Task OnDispatcherAsync(Func<Task> test)
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await test().WaitAsync(TimeSpan.FromSeconds(10));
                    finished.TrySetResult();
                }
                catch (Exception ex) { finished.TrySetException(ex); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return finished.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }
}
