using Dockhaven.Files;

namespace Dockhaven.Services;

/// <summary>
/// The cat's two settings (coat and activity, held as 0-based numbers in the dock settings) and the things it reacts to.
/// USB arrivals and finished transfers are only read here: nothing in them changes.
/// </summary>
internal static class CatOptions
{
    private static bool _hooked;
    private static readonly HashSet<int> Seen = [];

    internal static CatCoat Coat { get; private set; }
    internal static CatActivity Activity { get; private set; } = CatActivity.Playful;

    internal static event Action? Changed;
    internal static event Action<CatEvent>? Reacted;

    internal static CatCoat ToCoat(int value) => Enum.IsDefined((CatCoat)value) ? (CatCoat)value : CatCoat.Ginger;
    internal static CatActivity ToActivity(int value) => Enum.IsDefined((CatActivity)value) ? (CatActivity)value : CatActivity.Playful;

    internal static void Set(int coat, int activity)
    {
        var (c, a) = (ToCoat(coat), ToActivity(activity));
        if (c == Coat && a == Activity) return;
        (Coat, Activity) = (c, a);
        Changed?.Invoke();
    }

    internal static void Raise(CatEvent kind) => Reacted?.Invoke(kind);

    /// <summary>Starts listening for USB arrivals and finished transfers (once, on the UI thread).</summary>
    internal static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        UsbDeviceWatcher.Arrived += _ => Raise(CatEvent.UsbArrival);
        TransferList.Changed += job =>
        {
            if (ShouldReact(job)) Raise(CatEvent.TransferDone);
        };
        // A removed job never changes again, so its id no longer needs remembering.
        TransferList.Removed += Forget;
    }

    internal static bool ShouldReact(TransferProgress job) => job.State == TransferState.Done && Seen.Add(job.Id);

    internal static void Forget(TransferProgress job) => Seen.Remove(job.Id);

    internal static int SeenCount => Seen.Count;
}
