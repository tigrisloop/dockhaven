using System.Collections.Immutable;
using System.Numerics;
using System.Windows;

namespace Dockhaven.Services.Tiling;

internal enum TilingLayout { Bsp, Columns, Rows, Monocle }
internal enum TilingDirection { Left, Right, Up, Down }

/// <summary>Immutable layout for one display and virtual desktop. Work areas and results are in screen pixels; gaps are in DIPs.</summary>
internal sealed class TilingLayouts(TilingLayout kind)
{
    private abstract record Node(int Count);
    private sealed record Leaf(nint Window) : Node(1);
    private sealed record Split(Node First, Node Second, double? Share = null) : Node(First.Count + Second.Count);

    // MinWidth and MinHeight count the pixels required with no gaps.
    private sealed record Plan(Node Node, int MinWidth, int MinHeight, bool Across = false, Plan? First = null, Plan? Second = null);

    private readonly Node? _root;
    private readonly ImmutableHashSet<nint> _floating = [];

    private TilingLayouts(TilingLayout kind, Node? root, ImmutableHashSet<nint> floating) : this(kind)
    {
        _root = root;
        _floating = floating;
    }

    /// <summary>All tiled IDs in layout order, including those waiting for space.</summary>
    internal IEnumerable<nint> Windows => Leaves(_root);
    internal bool IsFloating(nint window) => _floating.Contains(window);

    internal TilingLayouts Add(nint window, nint beside = 0)
    {
        if (window == 0 || IsFloating(window) || HasWindow(_root, window)) return this;
        return new(kind, Insert(_root, new Leaf(window), beside), _floating);
    }

    internal TilingLayouts Remove(nint window)
    {
        var root = Without(_root, window);
        var floating = _floating.Remove(window);
        return ReferenceEquals(root, _root) && ReferenceEquals(floating, _floating) ? this : new(kind, root, floating);
    }

    internal TilingLayouts Float(nint window)
    {
        var root = Without(_root, window);
        return ReferenceEquals(root, _root) ? this : new(kind, root, _floating.Add(window));
    }

    internal TilingLayouts Retile(nint window, nint beside = 0) =>
        IsFloating(window) ? new(kind, Insert(_root, new Leaf(window), beside), _floating.Remove(window)) : this;

    /// <summary>Returns only valid, positive frames. An ID with no space remains tiled and can reappear when space opens up.</summary>
    internal IReadOnlyList<(nint Window, Int32Rect Bounds)> Arrange(Int32Rect work, int gap = 0, uint dpi = 96) =>
        MakePlan(work) is { } plan ? Arrange(plan, work, gap, dpi) : [];

    /// <summary>The next tile in that direction, or zero at an edge. Aligned tiles win over diagonal ones.</summary>
    internal nint Focus(nint window, TilingDirection direction, Int32Rect work, int gap = 0, uint dpi = 96) =>
        Neighbour(Arrange(work, gap, dpi), window, direction);

    internal TilingLayouts Swap(nint window, TilingDirection direction, Int32Rect work, int gap = 0, uint dpi = 96)
    {
        nint target = Focus(window, direction, work, gap, dpi);
        return SwapWith(window, target);
    }

    internal TilingLayouts SwapWith(nint window, nint target) =>
        window == target || !HasWindow(_root, window) || !HasWindow(_root, target)
            ? this : new(kind, SwapLeaves(_root!, window, target), _floating);

    /// <summary>Changes the shared split when there is a tile on that side. A positive fraction grows the source side.</summary>
    internal TilingLayouts Resize(nint window, TilingDirection direction, double delta, Int32Rect work, int gap = 0, uint dpi = 96)
    {
        if (!double.IsFinite(delta) || delta == 0 || MakePlan(work) is not { } plan) return this;
        nint target = Neighbour(Arrange(plan, work, gap, dpi), window, direction);
        if (target == 0) return this;
        var root = ResizeSplit(plan, window, target, direction, delta);
        return ReferenceEquals(root, _root) ? this : new(kind, root, _floating);
    }

    private Node Insert(Node? node, Leaf leaf, nint beside)
    {
        if (node is null) return leaf;
        if (kind != TilingLayout.Bsp) return Append(node, leaf);
        return HasWindow(node, beside) ? InsertBeside(node, leaf, beside) : InsertBalanced(node, leaf);
    }

    private static Node Append(Node node, Leaf leaf) =>
        node is Split split && !BitOperations.IsPow2(node.Count)
            ? new Split(split.First, Append(split.Second, leaf), split.Share)
            : new Split(node, leaf);

    private static Node InsertBeside(Node node, Leaf leaf, nint beside)
    {
        if (node is not Split split) return new Split(node, leaf);
        return HasWindow(split.First, beside)
            ? new Split(InsertBeside(split.First, leaf, beside), split.Second, split.Share)
            : new Split(split.First, InsertBeside(split.Second, leaf, beside), split.Share);
    }

    private static Node InsertBalanced(Node node, Leaf leaf)
    {
        if (node is not Split split) return new Split(node, leaf);
        return split.First.Count <= split.Second.Count
            ? new Split(InsertBalanced(split.First, leaf), split.Second, split.Share)
            : new Split(split.First, InsertBalanced(split.Second, leaf), split.Share);
    }

    private static Node? Without(Node? node, nint window)
    {
        if (node is Leaf leaf) return leaf.Window == window ? null : leaf;
        if (node is not Split split) return node;
        var first = Without(split.First, window);
        if (!ReferenceEquals(first, split.First)) return first is null ? split.Second : new Split(first, split.Second, split.Share);
        var second = Without(split.Second, window);
        if (!ReferenceEquals(second, split.Second)) return second is null ? split.First : new Split(split.First, second, split.Share);
        return split;
    }

    private static bool HasWindow(Node? node, nint window) => node switch
    {
        Leaf leaf => leaf.Window == window,
        Split split => HasWindow(split.First, window) || HasWindow(split.Second, window),
        _ => false
    };

    private static IEnumerable<nint> Leaves(Node? node)
    {
        if (node is Leaf leaf) yield return leaf.Window;
        if (node is not Split split) yield break;
        foreach (nint window in Leaves(split.First)) yield return window;
        foreach (nint window in Leaves(split.Second)) yield return window;
    }

    private Plan? MakePlan(Int32Rect work)
    {
        if (_root is null || work.Width <= 0 || work.Height <= 0
            || (long)work.X + work.Width > int.MaxValue || (long)work.Y + work.Height > int.MaxValue)
            return null;
        if (kind == TilingLayout.Monocle) return new(_root, 1, 1);

        bool landscape = work.Width >= work.Height;
        if (kind != TilingLayout.Bsp) return Measure(_root, kind == TilingLayout.Columns, alternate: false);

        var plan = Measure(_root, landscape, alternate: true);
        // On a narrow area, a strip can keep every tile visible even when the requested BSP shape cannot fit.
        bool stripFits = Math.Max(work.Width, work.Height) >= _root.Count || Math.Min(work.Width, work.Height) == 1;
        return stripFits && (plan.MinWidth > work.Width || plan.MinHeight > work.Height)
            ? Measure(_root, landscape, alternate: false) : plan;
    }

    private static Plan Measure(Node node, bool across, bool alternate)
    {
        if (node is not Split split) return new(node, 1, 1);
        var first = Measure(split.First, across ^ alternate, alternate);
        var second = Measure(split.Second, across ^ alternate, alternate);
        return new(node,
            across ? first.MinWidth + second.MinWidth : Math.Max(first.MinWidth, second.MinWidth),
            across ? Math.Max(first.MinHeight, second.MinHeight) : first.MinHeight + second.MinHeight,
            across, first, second);
    }

    private IReadOnlyList<(nint Window, Int32Rect Bounds)> Arrange(Plan plan, Int32Rect work, int gap, uint dpi)
    {
        long wanted = ((long)Math.Max(0, gap) * (dpi == 0 ? 96u : dpi) + 48) / 96;
        int pixelGap = (int)Math.Max(0, Math.Min(wanted, Math.Min(
            (work.Width - plan.MinWidth) / ((long)plan.MinWidth + 1),
            (work.Height - plan.MinHeight) / ((long)plan.MinHeight + 1))));
        var inside = new Int32Rect(work.X + pixelGap, work.Y + pixelGap, work.Width - 2 * pixelGap, work.Height - 2 * pixelGap);
        if (kind == TilingLayout.Monocle) return [.. Windows.Select(window => (window, inside))];

        var tiles = new List<(nint Window, Int32Rect Bounds)>();
        Place(plan, inside, pixelGap, tiles);
        return tiles;
    }

    private void Place(Plan plan, Int32Rect area, int gap, List<(nint Window, Int32Rect Bounds)> tiles)
    {
        if (area.Width == 0 || area.Height == 0) return;
        if (plan.Node is Leaf leaf)
        {
            tiles.Add((leaf.Window, area));
            return;
        }

        var split = (Split)plan.Node;
        var first = plan.First!;
        var second = plan.Second!;
        int extent = (plan.Across ? area.Width : area.Height) - gap;
        int firstMinimum = Minimum(first, plan.Across, gap);
        int secondMinimum = Minimum(second, plan.Across, gap);
        int cut;
        if ((long)firstMinimum + secondMinimum <= extent)
        {
            double share = split.Share ?? DefaultShare(split);
            cut = Math.Clamp((int)Math.Round(extent * share, MidpointRounding.AwayFromZero), firstMinimum, extent - secondMinimum);
        }
        else
        {
            cut = kind == TilingLayout.Bsp && extent > 1
                ? extent / 2
                : Math.Min(firstMinimum, extent);
        }
        if (plan.Across)
        {
            Place(first, new(area.X, area.Y, cut, area.Height), gap, tiles);
            Place(second, new(area.X + cut + gap, area.Y, extent - cut, area.Height), gap, tiles);
        }
        else
        {
            Place(first, new(area.X, area.Y, area.Width, cut), gap, tiles);
            Place(second, new(area.X, area.Y + cut + gap, area.Width, extent - cut), gap, tiles);
        }
    }

    private static int Minimum(Plan plan, bool across, int gap)
    {
        int pixels = across ? plan.MinWidth : plan.MinHeight;
        return pixels + (pixels - 1) * gap;
    }

    private double DefaultShare(Split split) =>
        kind == TilingLayout.Bsp ? 0.5 : (double)split.First.Count / split.Count;

    private static nint Neighbour(IReadOnlyList<(nint Window, Int32Rect Bounds)> tiles, nint window, TilingDirection direction)
    {
        var source = tiles.FirstOrDefault(tile => tile.Window == window);
        if (source.Window == 0) return 0;
        bool across = IsAcross(direction);
        var (start, end) = Span(source.Bounds, across);
        var (low, high) = Span(source.Bounds, !across);
        (bool Diagonal, long Distance, long Offset) best = (true, long.MaxValue, long.MaxValue);
        nint target = 0;
        foreach (var tile in tiles)
        {
            var (from, to) = Span(tile.Bounds, across);
            long distance = IsBackwards(direction) ? start - to : from - end;
            if (distance < 0) continue;
            var (near, far) = Span(tile.Bounds, !across);
            var score = (near >= high || far <= low, distance, Math.Abs(low + high - near - far));
            if (score.CompareTo(best) >= 0) continue;
            best = score;
            target = tile.Window;
        }
        return target;
    }

    private static (long Start, long End) Span(Int32Rect rect, bool across) =>
        across ? (rect.X, (long)rect.X + rect.Width) : (rect.Y, (long)rect.Y + rect.Height);

    private static bool IsAcross(TilingDirection direction) => direction is TilingDirection.Left or TilingDirection.Right;
    private static bool IsBackwards(TilingDirection direction) => direction is TilingDirection.Left or TilingDirection.Up;

    private static Node SwapLeaves(Node node, nint first, nint second) => node switch
    {
        Leaf leaf when leaf.Window == first => new Leaf(second),
        Leaf leaf when leaf.Window == second => new Leaf(first),
        Split split => new Split(SwapLeaves(split.First, first, second), SwapLeaves(split.Second, first, second), split.Share),
        _ => node
    };

    private Node ResizeSplit(Plan plan, nint window, nint target, TilingDirection direction, double delta)
    {
        var split = (Split)plan.Node;
        bool sourceFirst = HasWindow(split.First, window);
        bool targetFirst = HasWindow(split.First, target);
        if (sourceFirst == targetFirst)
        {
            var child = sourceFirst ? plan.First! : plan.Second!;
            var resized = ResizeSplit(child, window, target, direction, delta);
            if (ReferenceEquals(resized, child.Node)) return split;
            return sourceFirst ? new Split(resized, split.Second, split.Share) : new Split(split.First, resized, split.Share);
        }

        if (plan.Across != IsAcross(direction) || sourceFirst == IsBackwards(direction)) return split;
        double natural = DefaultShare(split);
        double old = split.Share ?? natural;
        // A membership change can leave an existing share outside the new bounds. Never move it against the request.
        double minimum = Math.Min(0.1, Math.Min(natural, old));
        double maximum = Math.Max(0.9, Math.Max(natural, old));
        double share = Math.Clamp(old + (sourceFirst ? delta : -delta), minimum, maximum);
        return share == old ? split : new Split(split.First, split.Second, share);
    }
}
