namespace Dockhaven.Services;

/// <summary>
/// Which dock layout lines are worth keeping in the log: each layout once per run, and no more than <see cref="Limit"/>. Writing every
/// change filled the log within a day and pushed the evidence of an exit out of it.
/// </summary>
internal sealed class FitNotes
{
    internal const int Limit = 40;
    private readonly HashSet<string> _seen = [];

    internal bool Worth(string layout) => _seen.Count < Limit && _seen.Add(layout);
}
