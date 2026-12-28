using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

internal sealed class ClipboardClip(string text, BitmapSource? image = null)
{
    public string Text { get; } = text;
    public BitmapSource? Image { get; } = image;
    public long ImageBytes => Image is { } bitmap ? (long)bitmap.PixelWidth * bitmap.PixelHeight * 4 : 0;
    public bool Pinned { get; set; }
}

/// <summary>
/// The copies of this session, newest first: held in memory only. The Clipboard widget records into it while it is on (and keeps
/// private copies out); the widget and the Clipboard view of Quick Search show it.
/// </summary>
internal sealed class ClipboardHistory(Action<ClipboardClip> write, Func<uint> sequence)
{
    private const int MaxUnpinned = 30;
    private const int MaxImages = 6;
    private const long ImageBudget = 32 * 1024 * 1024;

    internal static ClipboardHistory Shared { get; } = new(
        clip => { if (clip.Image is { } image) Clipboard.SetImage(image); else Clipboard.SetText(clip.Text); },
        GetClipboardSequenceNumber);

    private readonly List<ClipboardClip> _clips = [];
    private bool _recording;

    public IReadOnlyList<ClipboardClip> Clips => _clips;

    /// <summary>The widget is on and listening; off, nothing is recorded.</summary>
    public bool Recording
    {
        get => _recording;
        set
        {
            if (_recording == value) return;
            _recording = value;
            Changed?.Invoke();
        }
    }

    /// <summary>The clipboard's number after the last <see cref="Copy"/>: that change is ours, not a new copy of the person's.</summary>
    public uint OwnSequence { get; private set; }

    public event Action? Changed;

    public void Add(ClipboardClip added)
    {
        var existing = added.Image is null ? _clips.FirstOrDefault(c => c.Image is null && c.Text == added.Text) : null;
        var clip = existing ?? added;
        if (existing is not null) _clips.Remove(existing);
        _clips.Insert(0, clip);
        foreach (var old in _clips.Where(c => !c.Pinned).Skip(MaxUnpinned).ToList()) _clips.Remove(old);
        var imageBytes = _clips.Sum(c => c.ImageBytes);
        var imageCount = _clips.Count(c => c.Image is not null);
        foreach (var old in _clips.Where(c => c.Image is not null && !c.Pinned).Reverse().ToArray())
        {
            if (imageBytes <= ImageBudget && imageCount <= MaxImages) break;
            _clips.Remove(old);
            imageBytes -= old.ImageBytes;
            imageCount--;
        }
        Changed?.Invoke();
    }

    /// <summary>Whether a new picture of this size could be kept beside the pinned ones.</summary>
    public bool RoomForImage(long bytes) =>
        _clips.Count(c => c.Image is not null && c.Pinned) < MaxImages && bytes + _clips.Where(c => c.Pinned).Sum(c => c.ImageBytes) <= ImageBudget;

    public void TogglePin(ClipboardClip clip)
    {
        clip.Pinned = !clip.Pinned;
        Changed?.Invoke();
    }

    public void Remove(ClipboardClip clip)
    {
        _clips.Remove(clip);
        Changed?.Invoke();
    }

    public void ClearUnpinned()
    {
        _clips.RemoveAll(c => !c.Pinned);
        Changed?.Invoke();
    }

    public void Clear()
    {
        _clips.Clear();
        Changed?.Invoke();
    }

    /// <summary>Pinned clips on top, each group newest first.</summary>
    public IEnumerable<ClipboardClip> Find(string filter) => _clips.OrderByDescending(c => c.Pinned)
        .Where(c => c.Text.Contains(filter.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>
    /// Puts a clip back on the clipboard and at the top. False while another app holds the clipboard, while nothing is recorded and
    /// for a clip that is no longer in the list.
    /// </summary>
    public bool Copy(ClipboardClip clip)
    {
        if (!Recording || !_clips.Contains(clip)) return false;
        try { write(clip); }
        catch (ExternalException) { return false; }
        OwnSequence = sequence();
        _clips.Remove(clip);
        _clips.Insert(0, clip);
        Changed?.Invoke();
        return true;
    }

    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
}
