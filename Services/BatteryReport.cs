using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace Dockhaven.Services;

/// <summary>One battery of the report. Capacities are mWh, unless <paramref name="Relative"/> says the battery only gives shares.</summary>
internal sealed record BatteryCell(int? Design, int? Full, int? Cycles, bool Relative)
{
    /// <summary>The share of the new capacity that is gone, in percent; null when the report does not say.</summary>
    internal int? Wear => Design is { } design && Full is { } full ? Math.Max(0, (int)Math.Round(100 - full * 100.0 / design)) : null;
}

/// <summary>The full-charge capacity at one time, from the report's history.</summary>
internal sealed record CapacityPoint(DateTime Date, int Full, int? Design);

/// <summary>What Dockhaven keeps of a battery report: no computer name and no serial number.</summary>
internal sealed record BatteryHealth(string Maker, IReadOnlyList<BatteryCell> Batteries, IReadOnlyList<CapacityPoint> History);

/// <summary>
/// Battery health from <c>powercfg /batteryreport /xml</c>. Run only when the user opens the view; the file holds the computer
/// name and serial numbers, so it is deleted right after. The format is not documented: every value may be missing.
/// </summary>
internal static class BatteryReport
{
    private const string FilePrefix = "Dockhaven-battery-";

    // Quitting ends the reports that are being read and waits until their files are gone.
    private static CancellationTokenSource _quit = new();
    private static int _reading;

    private static string TempFolder => Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);

    /// <summary>Null when the text is not a report with a battery in it.</summary>
    internal static BatteryHealth? Parse(string xml)
    {
        XElement? root;
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            root = XDocument.Load(reader).Root;
        }
        catch (XmlException) { return null; }
        if (root is null) return null;

        var batteries = Children(Child(root, "Batteries"))
            .Where(e => e.Name.LocalName == "Battery")
            .Select(e => new BatteryCell(Number(e, "DesignCapacity"), Number(e, "FullChargeCapacity"), Number(e, "CycleCount"),
                Value(e, "RelativeCapacity") is "1" or "true"))
            .ToList();
        if (batteries.Count == 0) return null;

        var history = Children(Child(root, "History"))
            .Select(e => (Full: Number(e, "FullChargeCapacity"), Design: Number(e, "DesignCapacity"),
                Date: Date(Value(e, "LocalEndDate") ?? Value(e, "EndDate") ?? Value(e, "LocalStartDate") ?? Value(e, "StartDate"))))
            .Where(e => e.Full is not null && e.Date is not null)
            .Select(e => new CapacityPoint(e.Date!.Value, e.Full!.Value, e.Design))
            .OrderBy(p => p.Date)
            .GroupBy(p => (p.Date.Year, p.Date.Month))
            .Select(month => month.Last())
            .ToList();

        var maker = Value(Child(root, "SystemInformation"), "SystemManufacturer") ?? "";
        return new BatteryHealth(maker, batteries, history);
    }

    private static XElement? Child(XElement? parent, string name) => Children(parent).FirstOrDefault(e => e.Name.LocalName == name);

    private static IEnumerable<XElement> Children(XElement? parent) => parent?.Elements() ?? [];

    /// <summary>A field written as an attribute or as a child element, whatever the namespace.</summary>
    private static string? Value(XElement? element, string name)
    {
        var text = element?.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value ?? Child(element, name)?.Value;
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    /// <summary>A whole number above zero; zero is what a battery answers for a value it does not have.</summary>
    private static int? Number(XElement element, string name) =>
        int.TryParse(Value(element, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : null;

    /// <summary>The date as it is written, without moving it into this PC's time zone.</summary>
    private static DateTime? Date(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date.DateTime : null;

    /// <summary>The text key of the charge-limit tip for the laptop's maker (SystemManufacturer).</summary>
    internal static string TipKey(string? maker)
    {
        var first = (maker ?? "").Split([' ', ',', '.', '-'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToUpperInvariant();
        return "BatteryTip" + first switch
        {
            "LENOVO" => "Lenovo",
            "ASUS" or "ASUSTEK" => "Asus",
            "DELL" or "ALIENWARE" => "Dell",
            "HP" or "HEWLETT" => "Hp",
            "MICROSOFT" => "Surface",
            _ => "Other"
        };
    }

    /// <summary>
    /// Asks Windows for a report into <paramref name="folder"/> (the temporary folder), reads it and deletes it. Null when
    /// Windows gave none. <paramref name="cancel"/> ends the program and deletes its file. <paramref name="run"/> is replaced by
    /// the tests.
    /// </summary>
    internal static async Task<BatteryHealth?> ReadAsync(string? folder = null, Func<ProcessStartInfo, CancellationToken, Task<int>>? run = null,
        TimeSpan? limit = null, CancellationToken cancel = default)
    {
        folder ??= TempFolder;
        DeleteLeftOvers(folder);
        var file = Path.Combine(folder, $"{FilePrefix}{Guid.NewGuid():N}.xml");
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe")) { CreateNoWindow = true, UseShellExecute = false };
        foreach (var arg in new[] { "/batteryreport", "/output", file, "/xml" }) start.ArgumentList.Add(arg);
        if (!ShortcutPolicy.Allowed(start.FileName)) return null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel, _quit.Token);
        stop.CancelAfter(limit ?? TimeSpan.FromSeconds(30));
        Interlocked.Increment(ref _reading);
        try
        {
            stop.Token.ThrowIfCancellationRequested(); // left before it started
            if (await (run ?? RunAsync)(start, stop.Token).ConfigureAwait(false) != 0 || !File.Exists(file)) return null;
            return Parse(await File.ReadAllTextAsync(file, stop.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return null; } // the person left: not a failure
        catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            AppLog.Write($"Battery report failed: {ex.GetType().Name}");
            return null;
        }
        finally
        {
            Delete(file);
            Interlocked.Decrement(ref _reading);
        }
    }

    /// <summary>For quitting: ends every report that is being read and gives it about a second to delete its file.</summary>
    internal static void EndReading()
    {
        Interlocked.Exchange(ref _quit, new()).Cancel();
        SpinWait.SpinUntil(() => Volatile.Read(ref _reading) == 0, TimeSpan.FromSeconds(1));
    }

    /// <summary>Starts the program and waits; when it is cancelled it is stopped before this returns, so its file can be deleted.</summary>
    internal static async Task<int> RunAsync(ProcessStartInfo start, CancellationToken token)
    {
        using var process = Process.Start(start) ?? throw new InvalidOperationException("powercfg did not start.");
        try { await process.WaitForExitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill();
                process.WaitForExit(5000);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
            throw;
        }
        return process.ExitCode;
    }

    /// <summary>A report that stayed behind because Dockhaven ended while Windows was writing it.</summary>
    internal static void DeleteLeftOvers(string? folder = null)
    {
        folder ??= TempFolder;
        try
        {
            foreach (var old in Directory.EnumerateFiles(folder, FilePrefix + "*.xml"))
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(old) > TimeSpan.FromMinutes(5)) Delete(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void Delete(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
