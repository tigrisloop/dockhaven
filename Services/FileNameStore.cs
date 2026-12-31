using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Dockhaven.Services;

/// <summary>
/// The names of <see cref="FileNameIndex"/> in dockhaven_native.dll (native/src/names.rs): each folder's names and dates packed
/// into one block, which holds 200,000 of them in a third of the memory .NET objects take. Matches as OrdinalIgnoreCase does.
/// Not safe for two threads at once: the index holds its lock.
/// </summary>
internal sealed class FileNameStore : SafeHandleZeroOrMinusOneIsInvalid
{
    internal readonly record struct Item(string Name, long Written);

    private const string Library = "dockhaven_native";

    // The case rule is .NET's own, handed over once: every letter with the one it equals.
    private static bool _folded;

    internal FileNameStore() : base(true)
    {
        // Here and not in a static constructor, which would turn a lack of memory into an error of the type, for good.
        if (!Volatile.Read(ref _folded))
        {
            var pairs = CasePairs();
            Checked(Fold(pairs, pairs.Length));
            Volatile.Write(ref _folded, true);
        }
        var names = New();
        if (names == 0) throw new OutOfMemoryException();
        SetHandle(names);
    }

    /// <summary>-1 is the library's word for no memory: it must not end the dock, so it says so instead of failing itself.</summary>
    private static nint Checked(nint answer) => answer == -1 ? throw new OutOfMemoryException() : answer;

    protected override bool ReleaseHandle()
    {
        Free(handle);
        return true;
    }

    private FileNameStore(nint names) : base(true) => SetHandle(names);

    /// <summary>The same names under another owner; this one is left empty.</summary>
    internal FileNameStore Move()
    {
        var moved = new FileNameStore(handle);
        SetHandle(0);
        return moved;
    }

    /// <summary>
    /// Two numbers for each letter that OrdinalIgnoreCase takes for an earlier one: the letter and that one. Asked of the comparer
    /// itself: ToUpperInvariant goes by another table, which does not know the newest letters.
    /// </summary>
    internal static uint[] CasePairs()
    {
        var pairs = new List<uint>();
        var first = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        for (var letter = 0; letter <= 0x1FFFF; letter++)   // there is no case above plane 1
        {
            if (!Rune.IsValid(letter)) continue;
            var text = char.ConvertFromUtf32(letter);
            if (first.TryAdd(text, (uint)letter)) continue;
            pairs.Add((uint)letter);
            pairs.Add(first[text]);
        }
        return [.. pairs];
    }

    /// <summary>How many names are held, and how many folders are listed.</summary>
    internal (int Names, int Folders) Count
    {
        get
        {
            var names = Counted(this, out var folders);
            return ((int)names, (int)folders);
        }
    }

    internal bool Has(string folder) => Checked(Has(this, folder, folder.Length)) != 0;

    /// <summary>Lists a folder, in place of what was listed for it.</summary>
    internal void Put(string folder, IReadOnlyList<Item> items)
    {
        var text = new StringBuilder();
        var lengths = new int[items.Count];
        var written = new long[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            text.Append(items[i].Name);
            (lengths[i], written[i]) = (items[i].Name.Length, items[i].Written);
        }
        Checked(Put(this, folder, folder.Length, text.ToString(), lengths, written, items.Count));
    }

    /// <summary>Adds a name to a listed folder, in place of one that equals it. Nothing when the folder is not listed.</summary>
    internal void Add(string folder, Item item) => Checked(Add(this, folder, folder.Length, item.Name, item.Name.Length, item.Written));

    internal void Remove(string folder, string name) => Checked(Remove(this, folder, folder.Length, name, name.Length));

    /// <summary>The listing of a folder that is gone, and of all that was in it.</summary>
    internal void Forget(string folder) => Checked(Forget(this, folder, folder.Length));

    /// <summary>Every listed folder with its names, for saving.</summary>
    internal IEnumerable<(string Folder, List<Item> Items)> Folders()
    {
        var buffer = new char[4096];
        string? after = null;
        while (true)
        {
            var length = (int)Checked(Next(this, after, after?.Length ?? 0, buffer, buffer.Length));
            if (length == 0) yield break;
            if (length > buffer.Length) { buffer = new char[length * 2]; continue; }
            var at = 1 + buffer[0];
            after = new string(buffer, 1, buffer[0]);
            var items = new List<Item>();
            while (at < length)
            {
                int name = buffer[at];
                var written = buffer[at + 1] | (long)buffer[at + 2] << 16 | (long)buffer[at + 3] << 32 | (long)buffer[at + 4] << 48;
                items.Add(new(new string(buffer, at + 5, name), written));
                at += 5 + name;
            }
            yield return (after, items);
        }
    }

    /// <summary>
    /// The paths whose name has every word, a name that starts with the first before the others, then the newest, at most 50.
    /// Nothing when cancelled.
    /// </summary>
    internal IReadOnlyList<string> Search(IReadOnlyList<string> words, IReadOnlyList<string> excluded, CancellationToken cancel)
    {
        var wanted = string.Concat(words.Select(word => word + '\0'));
        var skip = string.Concat(excluded.Select(folder => folder + '\0'));
        var stop = GC.AllocateArray<int>(1, pinned: true);
        using var _ = cancel.Register(() => Volatile.Write(ref stop[0], 1));
        var buffer = new char[8192];
        while (true)
        {
            if (cancel.IsCancellationRequested) return [];
            var length = (int)Checked(Search(this, wanted, wanted.Length, skip, skip.Length, stop, buffer, buffer.Length));
            if (length <= buffer.Length) return new string(buffer, 0, length).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            buffer = new char[length];
        }
    }

    [DllImport(Library, EntryPoint = "dh_names_fold")] private static extern int Fold(uint[] pairs, nint length);
    [DllImport(Library, EntryPoint = "dh_names_new")] private static extern nint New();
    [DllImport(Library, EntryPoint = "dh_names_free")] private static extern void Free(nint names);
    [DllImport(Library, EntryPoint = "dh_names_count")] private static extern nint Counted(FileNameStore names, out nint folders);
    [DllImport(Library, EntryPoint = "dh_names_has", CharSet = CharSet.Unicode)]
    private static extern int Has(FileNameStore names, string folder, nint length);
    [DllImport(Library, EntryPoint = "dh_names_put", CharSet = CharSet.Unicode)]
    private static extern int Put(FileNameStore names, string folder, nint length, string text, int[] lengths, long[] written, nint count);
    [DllImport(Library, EntryPoint = "dh_names_add", CharSet = CharSet.Unicode)]
    private static extern int Add(FileNameStore names, string folder, nint length, string name, nint nameLength, long written);
    [DllImport(Library, EntryPoint = "dh_names_remove", CharSet = CharSet.Unicode)]
    private static extern int Remove(FileNameStore names, string folder, nint length, string name, nint nameLength);
    [DllImport(Library, EntryPoint = "dh_names_forget", CharSet = CharSet.Unicode)]
    private static extern int Forget(FileNameStore names, string folder, nint length);
    [DllImport(Library, EntryPoint = "dh_names_next", CharSet = CharSet.Unicode)]
    private static extern nint Next(FileNameStore names, string? after, nint afterLength, [Out] char[] buffer, nint room);
    [DllImport(Library, EntryPoint = "dh_names_search", CharSet = CharSet.Unicode)]
    private static extern nint Search(FileNameStore names, string words, nint wordsLength, string skip, nint skipLength, int[] stop,
        [Out] char[] buffer, nint room);
}
