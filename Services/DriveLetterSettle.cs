namespace Dockhaven.Services;

/// <summary>
/// Collects the drive letters of one USB disk over several polls. A card reader or a multi-partition stick mounts its volumes one after
/// another, so the first letter must not end the lookup: it is settled once the set has not grown for a few polls in a row.
/// </summary>
internal sealed class DriveLetterSettle(int quietPolls = 2)
{
    private readonly SortedSet<string> _letters = new(StringComparer.OrdinalIgnoreCase);
    private int _quiet;

    internal IReadOnlyList<string> Letters => [.. _letters];

    /// <summary>Adds what one poll saw; true when at least one letter is known and no new one appeared for the last polls.</summary>
    internal bool Add(IEnumerable<string> seen)
    {
        var before = _letters.Count;
        foreach (var letter in seen) if (!string.IsNullOrWhiteSpace(letter)) _letters.Add(letter.Trim().ToUpperInvariant());
        if (_letters.Count == 0) return false;
        _quiet = _letters.Count == before ? _quiet + 1 : 0;
        return _quiet >= quietPolls;
    }
}
