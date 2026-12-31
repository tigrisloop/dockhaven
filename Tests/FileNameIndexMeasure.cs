using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit.Abstractions;

namespace Dockhaven.Tests;

/// <summary>
/// What the own name index holds and how long a search takes, over 200,000 made-up names. Nothing of this PC is read: the list
/// is written as the index's own file into a temp folder and loaded, with no folder to scan. Runs only when asked:
/// DOCKHAVEN_MEASURE=1 dotnet test Tests/Dockhaven.Tests.csproj -c Release --filter "FullyQualifiedName~FileNameIndexMeasure"
/// The lines also go to the file named by DOCKHAVEN_MEASURE_OUT.
/// </summary>
[Collection(Timed.Name)]
public sealed class FileNameIndexMeasure(ITestOutputHelper output)
{
    private const int Names = 200_000;
    private static readonly string[] Words =
        ["report", "invoice", "photo", "setup", "backup", "notes", "draft", "final", "music", "video", "project", "data", "config",
         "index", "readme", "screenshot", "budget", "plan", "Résumé", "Überblick", "İstanbul", "ışık", "تقرير", "ملف", "Ελλάδα",
         "отчёт", "straße", "資料", "😀party"];
    private static readonly string[] Endings = [".txt", ".docx", ".pdf", ".jpg", ".png", ".xlsx", ".mp4", ".zip", ".json", ".dll", ""];
    private static readonly string[] Common = ["index.js", "desktop.ini", "README.md", "package.json", "thumbs.db", "License.txt", "__init__.py"];
    private static readonly string[] Queries =
        ["report", "REPORT", "e", "inv 2", "screenshot final png", "résumé", "überblick", "istanbul", "İSTANBUL", "IŞIK", "ışık",
         "تقرير", "ελλάδα", "ОТЧЁТ", "straße", "STRASSE", "資料", "😀PARTY", "qzxnothing", "readme.md", "_042"];

    [Fact]
    public void Measure()
    {
        if (Environment.GetEnvironmentVariable("DOCKHAVEN_MEASURE") != "1") return;
        var temp = Directory.CreateTempSubdirectory("dh-n3-measure-");
        var file = Path.Combine(temp.FullName, "file-name-index.bin");
        Write(file);
        var index = new FileNameIndex(file, () => [], () => false, TimeSpan.FromDays(1));
        try
        {
            var (managed, process) = Held();
            var clock = Stopwatch.StartNew();
            index.Start([]);
            NameIndexFixture.Until(() => index.Read() is { Names: Names });
            var loaded = clock.Elapsed.TotalMilliseconds;
            var (managedAfter, processAfter) = Held();
            Say($"names {Names}, file {new FileInfo(file).Length / 1048576.0:0.0} MB, loaded in {loaded:0} ms");
            Say($"held: managed heap {(managedAfter - managed) / 1048576.0:0.0} MB, private bytes {(processAfter - process) / 1048576.0:0.0} MB");

            var settings = new FileSearchSettings { ExcludedFolders = [@"Q:\qzx\f7"] };
            var answers = new StringBuilder();
            foreach (var query in Queries)
            {
                var given = index.Search(query, settings, CancellationToken.None);
                answers.Append(query).Append('\n').AppendJoin('\n', given).Append('\n');
                var times = new double[31];
                for (var i = 0; i < times.Length; i++)
                {
                    clock.Restart();
                    index.Search(query, settings, CancellationToken.None);
                    times[i] = clock.Elapsed.TotalMilliseconds;
                }
                Array.Sort(times);
                Say($"query \"{query}\": median {times[15]:0.00} ms, slowest {times[^1]:0.00} ms, {given.Count} hits");
            }
            Say("answers " + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(answers.ToString())))[..16]);
        }
        finally
        {
            index.Stop();
            File.Delete(file);
            temp.Delete();
        }
    }

    private static (long Managed, long Process) Held()
    {
        for (var i = 0; i < 2; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
            GC.WaitForPendingFinalizers();
        }
        using var process = Process.GetCurrentProcess();
        return (GC.GetTotalMemory(true), process.PrivateMemorySize64);
    }

    private void Say(string line)
    {
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("DOCKHAVEN_MEASURE_OUT") is { Length: > 0 } to) File.AppendAllText(to, line + Environment.NewLine);
    }

    /// <summary>A made-up tree, the same every time: 10 names to a folder, two fifths of the names common to many folders.</summary>
    private static void Write(string file)
    {
        var random = new Random(3);
        string Word() => Words[random.Next(Words.Length)];
        var folders = new List<string> { @"Q:\qzx" };
        while (folders.Count < Names / 10)
            folders.Add($@"{folders[random.Next(folders.Count / 4, folders.Count)]}\f{folders.Count}");
        using var writer = new BinaryWriter(new FileStream(file, FileMode.Create));
        writer.Write(0x494E4844u);
        writer.Write(1);
        writer.Write(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks);
        writer.Write(Names);
        writer.Write(folders.Count);
        var start = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
        long written = 0;
        foreach (var folder in folders)
        {
            writer.Write(folder);
            writer.Write(10);
            for (var i = 0; i < 10; i++)
            {
                writer.Write(random.Next(5) < 2 ? Common[random.Next(Common.Length)]
                    : $"{Word()} {Word()}_{random.Next(10_000):000}{Endings[random.Next(Endings.Length)]}");
                // Every date its own: the order among names of one date is not defined.
                writer.Write(start + ++written * 7919 % 200_003 * TimeSpan.TicksPerMinute);
            }
        }
    }
}
