using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Files;

public enum TransferKind { Copy, Move }

public enum TransferState { Preparing, Working, Done, Canceled, Partial, Failed }

/// <summary>One copy or move request: what, where, and how it ended. The self-checks read it; the dock itself passes none.</summary>
internal sealed class TransferProgress
{
    private static int _next;

    internal TransferProgress(TransferKind kind, IReadOnlyList<string> sources, string destination)
    {
        Id = Interlocked.Increment(ref _next);
        Kind = kind;
        Sources = sources;
        Destination = destination;
        ItemsTotal = sources.Count;
        StartedAt = DateTime.UtcNow;
    }

    internal int Id { get; }
    internal TransferKind Kind { get; }
    internal IReadOnlyList<string> Sources { get; }
    internal string Destination { get; }
    internal TransferState State { get; set; } = TransferState.Preparing;
    internal int ItemsTotal { get; }
    internal int ItemsDone { get; set; }
    internal TransferEngine? UsedEngine { get; set; }
    internal bool UsesCom => UsedEngine == TransferEngine.Auto;
    internal double WorkTotal { get; set; }
    internal double WorkDone { get; set; }
    internal string? Error { get; set; }
    internal DateTime StartedAt { get; }
    internal DateTime? EndedAt { get; set; }

    internal bool IsActive => State is TransferState.Preparing or TransferState.Working;

    /// <summary>
    /// How a finished request is reported. A COM run that finished some but not all sources is Partial; otherwise an abort is
    /// Canceled, a nonzero result or incomplete COM count is Failed, and the rest is Done. An empty request is never Done.
    /// </summary>
    internal static TransferState ResolveFinalState(int resultCode, bool aborted, int itemsDone, int itemsTotal, bool comPath)
    {
        if (itemsTotal <= 0) return TransferState.Failed;
        if (comPath && itemsDone > 0 && itemsDone < itemsTotal) return TransferState.Partial;
        if (aborted) return TransferState.Canceled;
        if (resultCode != 0 || (comPath && itemsDone < itemsTotal)) return TransferState.Failed;
        return TransferState.Done;
    }
}

/// <summary>The tracked transfers. Changes are applied in order on the UI thread (inline when there is no dispatcher).</summary>
internal static class TransferList
{
    private static readonly TimeSpan KeepFinished = TimeSpan.FromSeconds(5);
    private static readonly List<TransferProgress> Items = [];
    private static readonly object Gate = new();
    private static DispatcherTimer? _cleanup;

    /// <summary>Where updates are shown. Tests set it to null: the test host's Application belongs to a thread that no longer pumps messages.</summary>
    internal static Func<Dispatcher?> DispatcherSource { get; set; } = () => Application.Current?.Dispatcher;

    internal static event Action<TransferProgress>? Changed;
    internal static event Action<TransferProgress>? Removed;

    internal static IReadOnlyList<TransferProgress> Jobs
    {
        get { lock (Gate) return [.. Items]; }
    }

    /// <summary>True while any transfer is preparing or running.</summary>
    internal static bool HasActiveJobs
    {
        get { lock (Gate) return Items.Any(job => job.IsActive); }
    }

    internal static TransferProgress Begin(TransferKind kind, IReadOnlyList<string> sources, string destination)
    {
        var job = new TransferProgress(kind, sources, destination);
        Update(job, _ => { lock (Gate) Items.Add(job); });
        return job;
    }

    /// <summary>Applies <paramref name="change"/> and raises Changed. A job that already ended ignores later progress.</summary>
    internal static void Update(TransferProgress job, Action<TransferProgress> change)
    {
        void Apply()
        {
            bool known;
            lock (Gate) known = Items.Contains(job);
            if (known && !job.IsActive) return;
            change(job);
            if (!job.IsActive && job.EndedAt is null) job.EndedAt = DateTime.UtcNow;
            Changed?.Invoke(job);
            if (!job.IsActive) ScheduleCleanup();
        }
        var dispatcher = DispatcherSource();
        if (dispatcher is null || dispatcher.CheckAccess()) Apply();
        else if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return; // nothing is left to show it
        else
        {
            try
            {
                // Bounded wait: a dispatcher that is not pumping (a stalled UI, or a test's App whose thread is busy or gone) must not freeze
                // the copy thread forever. When it never started Apply, take it back and run it here.
                var operation = dispatcher.InvokeAsync(Apply);
                if (operation.Wait(TimeSpan.FromSeconds(2)) == DispatcherOperationStatus.Pending && operation.Abort()) Apply();
                else operation.Wait();
            }
            catch (OperationCanceledException) { /* the app began shutting down while this waited */ }
        }
    }

    /// <summary>Removes finished jobs older than five seconds; returns how many went.</summary>
    internal static int RemoveFinished(DateTime nowUtc)
    {
        List<TransferProgress> gone;
        lock (Gate)
        {
            gone = Items.Where(job => !job.IsActive && job.EndedAt is { } ended && nowUtc - ended >= KeepFinished).ToList();
            foreach (var job in gone) Items.Remove(job);
        }
        foreach (var job in gone) Removed?.Invoke(job);
        return gone.Count;
    }

    private static void ScheduleCleanup()
    {
        if (DispatcherSource() is not { } dispatcher) return;
        _cleanup ??= new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        _cleanup.Tick -= Tick;
        _cleanup.Tick += Tick;
        _cleanup.Start();
    }

    private static void Tick(object? sender, EventArgs e)
    {
        RemoveFinished(DateTime.UtcNow);
        bool empty;
        lock (Gate) empty = Items.All(job => !job.IsActive) && Items.Count == 0;
        if (empty) _cleanup?.Stop();
    }

    /// <summary>Test hook: forget everything.</summary>
    internal static void Reset()
    {
        lock (Gate) Items.Clear();
    }
}

/// <summary>The island's cards for Dockhaven's own transfers (<see cref="TransferList"/>). It only listens: with none running it does nothing.</summary>
internal static class TransferCards
{
    private const string Prefix = "transfer:";

    internal static Action Start(LiveActivities board)
    {
        var ui = Dispatcher.CurrentDispatcher;
        void Show(TransferProgress job)
        {
            var id = Prefix + job.Id;
            if (!job.IsActive)
            {
                board.Remove(id);
                return;
            }
            var to = Path.GetFileName(Path.TrimEndingDirectorySeparator(job.Destination));
            var card = new LiveActivity(id, "IconCopy",
                UiText.Format(job.Kind == TransferKind.Move ? "LiveActivitiesMoving" : "LiveActivitiesCopying", to.Length > 0 ? to : job.Destination),
                LiveActivities.Transfer)
            {
                // Whole percents: a copy reports far more often than the line can show.
                Progress = job.WorkTotal > 0 ? Math.Floor(100 * Math.Clamp(job.WorkDone / job.WorkTotal, 0, 1)) / 100 : null
            };
            if (board.Cards.FirstOrDefault(c => c.Id == id) != card) board.Show(card);
        }
        void Changed(TransferProgress job)
        {
            // TransferList calls on the copy's own thread when the window thread did not answer in time.
            if (ui.CheckAccess()) Show(job);
            else ui.BeginInvoke(() => Show(job));
        }
        void All()
        {
            foreach (var job in TransferList.Jobs) Show(job);
        }
        void LanguageChanged(object? sender, PropertyChangedEventArgs e) => All();

        TransferList.Changed += Changed;
        UiText.Current.PropertyChanged += LanguageChanged;
        All();
        return () =>
        {
            TransferList.Changed -= Changed;
            UiText.Current.PropertyChanged -= LanguageChanged;
        };
    }
}
