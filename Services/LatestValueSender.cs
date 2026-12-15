namespace Dockhaven.Services;

/// <summary>
/// Sends the newest value of something dragged (a slider) one call at a time: while a send is running, newer values replace
/// older ones, so a slow display (DDC/CI takes a few hundred milliseconds a write) never builds up a queue and always ends on
/// the last value. Safe to call from any thread.
/// </summary>
internal sealed class LatestValueSender(Func<int, Task<bool>> send, Action<bool>? completed = null)
{
    private readonly object _lock = new();
    private int _value;
    private bool _running, _pending;

    public bool IsBusy { get { lock (_lock) return _running; } }

    public void Post(int value)
    {
        lock (_lock)
        {
            _value = value;
            if (_running) { _pending = true; return; }
            _running = true;
        }
        _ = Run();
    }

    private async Task Run()
    {
        while (true)
        {
            int value;
            lock (_lock) { _pending = false; value = _value; }
            var ok = false;
            try { ok = await send(value).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { AppLog.Write($"Sending {value}: {ex.Message}"); }
            lock (_lock)
            {
                if (!_pending) { _running = false; completed?.Invoke(ok); return; }
            }
        }
    }
}
