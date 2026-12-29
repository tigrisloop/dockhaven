using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

internal enum MarkKind { Arrow, Text, Step, Highlight, Blur, Cover }

/// <summary>One mark on a captured picture, in its pixels. Text and Step stand at <paramref name="From"/>.</summary>
internal sealed record CaptureMark(MarkKind Kind, Point From, Point To, string Text = "");

/// <summary>
/// The marks on a captured picture, with undo and redo, and how they look. It knows no window: <see cref="Draw"/> puts the drawn
/// marks on any surface.
/// </summary>
internal sealed class CaptureMarks
{
    private readonly Stack<CaptureMark[]> _undo = new(), _redo = new();
    private CaptureMark[] _marks = [];

    /// <summary>The marks in the order they were made.</summary>
    internal IReadOnlyList<CaptureMark> All => _marks;

    internal void Add(CaptureMark mark) => Change([.. _marks, mark]);

    /// <summary>Takes off the mark on top at this point; false when there is none.</summary>
    internal bool RemoveAt(Point at, double unit, Size? picture = null)
    {
        // What is drawn lies above what only changes pixels, the order Render gives them.
        var hit = Array.FindLastIndex(_marks, m => !Hides(m) && Contains(m, at, unit, picture));
        if (hit < 0) hit = Array.FindLastIndex(_marks, m => Hides(m) && Contains(m, at, unit, picture));
        if (hit < 0) return false;
        Change([.. _marks[..hit], .. _marks[(hit + 1)..]]);
        return true;
    }

    internal bool Undo() => Step(_undo, _redo);

    internal bool Redo() => Step(_redo, _undo);

    private void Change(CaptureMark[] marks)
    {
        _undo.Push(_marks);
        _redo.Clear();
        _marks = marks;
    }

    private bool Step(Stack<CaptureMark[]> from, Stack<CaptureMark[]> to)
    {
        if (!from.TryPop(out var marks)) return false;
        to.Push(_marks);
        _marks = marks;
        return true;
    }

    /// <summary>
    /// For a picture that is being saved: gives it with blur and cover in its pixels, and <c>Keep</c>, which takes them out of the
    /// marks and out of every step of undo and redo, so that nothing brings back what they hid. All that can fail happens here,
    /// before <c>Keep</c>; the marks do not change until it is called. The same picture when there is nothing to hide.
    /// </summary>
    internal (BitmapSource Picture, Action Keep) Bake(BitmapSource picture, Func<BitmapSource, IReadOnlyList<CaptureMark>, BitmapSource>? render = null)
    {
        var hidden = _marks.Where(Hides).ToArray();
        if (hidden.Length == 0) return (picture, () => { });
        var baked = (render ?? Render)(picture, hidden);
        CaptureMark[] Drawn(CaptureMark[] marks) => [.. marks.Where(m => !hidden.Contains(m))];
        var now = Drawn(_marks);
        // Nearest first; a step that is now the same as the one before it is no step any more.
        List<CaptureMark[]> Shorter(Stack<CaptureMark[]> steps)
        {
            var near = now;
            var kept = new List<CaptureMark[]>();
            foreach (var step in steps.Select(Drawn))
                if (!step.SequenceEqual(near)) kept.Add(near = step);
            return kept;
        }
        static void Put(Stack<CaptureMark[]> steps, List<CaptureMark[]> kept)
        {
            steps.Clear();
            for (var i = kept.Count - 1; i >= 0; i--) steps.Push(kept[i]);
        }
        var (undo, redo) = (Shorter(_undo), Shorter(_redo));
        return (baked, () =>
        {
            Put(_undo, undo);
            Put(_redo, redo);
            _marks = now;
        });
    }

    internal static bool Hides(CaptureMark mark) => mark.Kind is MarkKind.Blur or MarkKind.Cover;

    // ---- the pixels ----

    /// <summary>
    /// The picture with the marks in its pixels: what is shown, and the only thing that may leave the editor. Blur and cover change
    /// the pixels first, so what they hide is in no part of the result, whatever else was drawn and in whatever order.
    /// </summary>
    internal static BitmapSource Render(BitmapSource picture, IReadOnlyList<CaptureMark> marks)
    {
        int width = picture.PixelWidth, height = picture.PixelHeight, stride = width * 4;
        var pixels = new byte[stride * height];
        new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, stride, 0);
        foreach (var mark in marks)
        {
            if (!Hides(mark) || Area(mark, width, height) is not { } area) continue;
            if (mark.Kind == MarkKind.Cover) Fill(pixels, stride, area, 28, 28, 30);
            else Blur(pixels, stride, area);
        }
        var done = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        done.Freeze();
        if (marks.All(Hides)) return done;
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawImage(done, new Rect(0, 0, width, height));
            Draw(context, marks, Unit(width, height), new Size(width, height));
        }
        var drawn = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        drawn.Render(visual);
        drawn.Freeze();
        return drawn;
    }

    /// <summary>The pixels a mark's rectangle touches, inside the picture; null when there are none.</summary>
    internal static Int32Rect? Area(CaptureMark mark, int width, int height)
    {
        var rect = new Rect(mark.From, mark.To);
        int left = (int)Math.Clamp(Math.Floor(rect.Left), 0, width), top = (int)Math.Clamp(Math.Floor(rect.Top), 0, height);
        int right = (int)Math.Clamp(Math.Ceiling(rect.Right), 0, width), bottom = (int)Math.Clamp(Math.Ceiling(rect.Bottom), 0, height);
        return right > left && bottom > top ? new Int32Rect(left, top, right - left, bottom - top) : null;
    }

    /// <summary>
    /// Blur: one colour for the whole marked part, its rounded average, in a fixed pattern of lighter and darker blocks of 48 to 96
    /// pixels so that it still looks like a blur. Where the ink was inside the part has no say in any pixel, so not even a large digit
    /// keeps a shape. A rest narrower than a block joins its neighbour.
    /// </summary>
    private static void Blur(byte[] pixels, int stride, Int32Rect area)
    {
        long blue = 0, green = 0, red = 0, count = (long)area.Width * area.Height;
        for (var y = area.Y; y < area.Y + area.Height; y++)
            for (var i = y * stride + area.X * 4; i < y * stride + (area.X + area.Width) * 4; i += 4)
            {
                blue += pixels[i];
                green += pixels[i + 1];
                red += pixels[i + 2];
            }
        static int Rounded(long value) => (int)(value / 32 * 32 + 16); // 16 to 240, so a shade of 12 still fits a byte
        int b = Rounded(blue / count), g = Rounded(green / count), r = Rounded(red / count);
        var size = Math.Clamp(Math.Min(area.Width, area.Height), 48, 96);
        int columns = Math.Max(1, area.Width / size), rows = Math.Max(1, area.Height / size);
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                int left = area.X + area.Width * column / columns, right = area.X + area.Width * (column + 1) / columns;
                int top = area.Y + area.Height * row / rows, bottom = area.Y + area.Height * (row + 1) / rows;
                var shade = ((column * 2 + row * 3) % 5 - 2) * 6; // from the block's place alone; neighbours differ
                Fill(pixels, stride, new Int32Rect(left, top, right - left, bottom - top), (byte)(b + shade), (byte)(g + shade), (byte)(r + shade));
            }
    }

    private static void Fill(byte[] pixels, int stride, Int32Rect area, byte blue, byte green, byte red)
    {
        for (var y = area.Y; y < area.Y + area.Height; y++)
            for (var i = y * stride + area.X * 4; i < y * stride + (area.X + area.Width) * 4; i += 4)
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (blue, green, red, 255);
    }

    // ---- what is drawn ----

    private static readonly Brush Red = Ui.Solid("#FFE5383B");
    private static readonly Brush Marker = Ui.Solid("#66FFD60A");

    /// <summary>The size the drawn marks take on a picture: larger on a capture of a large screen.</summary>
    internal static double Unit(int width, int height) => Math.Clamp(Math.Min(width, height) / 720.0, 1, 3);

    /// <summary>Arrows, highlights, steps and text. Blur and cover are not drawn: they are the pixels themselves (<see cref="Render"/>).</summary>
    internal static void Draw(DrawingContext context, IReadOnlyList<CaptureMark> marks, double unit, Size? picture = null)
    {
        var number = 0;
        foreach (var mark in marks)
            switch (mark.Kind)
            {
                case MarkKind.Highlight: context.DrawRectangle(Marker, null, new Rect(mark.From, mark.To)); break;
                case MarkKind.Arrow: Arrow(context, mark.From, mark.To, unit); break;
                case MarkKind.Step:
                    context.DrawEllipse(Red, new Pen(Brushes.White, 2 * unit), mark.From, StepRadius * unit, StepRadius * unit);
                    var digits = Words((++number).ToString(CultureInfo.InvariantCulture), 17 * unit, FontWeights.Bold);
                    context.DrawText(digits, new Point(mark.From.X - digits.Width / 2, mark.From.Y - digits.Height / 2));
                    break;
                case MarkKind.Text when !string.IsNullOrWhiteSpace(mark.Text):
                    var (words, box, pad) = Label(mark, unit, picture);
                    context.DrawRoundedRectangle(Red, null, box, 4 * unit, 4 * unit);
                    // A right-to-left line starts at its right end; wrapped words are laid out from the left edge of their width.
                    var start = words.FlowDirection == FlowDirection.RightToLeft && words.MaxTextWidth == 0 ? box.Right - pad.X : box.Left + pad.X;
                    context.DrawText(words, new Point(start, box.Top + pad.Y));
                    break;
            }
    }

    private const double StepRadius = 15, PadX = 7, PadY = 3;
    internal const double TextSize = 18;

    /// <summary>A white edge around a red arrow, so it shows on any background.</summary>
    private static void Arrow(DrawingContext context, Point from, Point to, double unit)
    {
        var along = to - from;
        var length = along.Length;
        if (length < 1) return;
        along /= length;
        var across = new Vector(-along.Y, along.X);
        var head = Math.Min(20 * unit, length);
        var neck = to - along * head;
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            path.BeginFigure(from + across * 2.5 * unit, true, true);
            path.PolyLineTo([neck + across * 2.5 * unit, neck + across * 9 * unit, to, neck - across * 9 * unit, neck - across * 2.5 * unit,
                from - across * 2.5 * unit], true, true);
        }
        context.DrawGeometry(null, new Pen(Brushes.White, 4 * unit) { LineJoin = PenLineJoin.Round }, shape);
        context.DrawGeometry(Red, null, shape);
    }

    /// <summary>
    /// The words of a text mark and the box behind them: it starts at the point and runs the way the words are read. On a picture of a
    /// known size it is moved back inside, words wider than the picture are wrapped, and letters and padding get smaller until the
    /// lines fit its height. Below 6 pixels nothing can be read: there the bottom is cut.
    /// </summary>
    internal static (FormattedText Words, Rect Box, Point Pad) Label(CaptureMark mark, double unit, Size? picture)
    {
        FormattedText words;
        double width, height;
        Point pad;
        for (var size = TextSize * unit; ; size *= 0.85)
        {
            pad = new Point(PadX * size / TextSize, PadY * size / TextSize);
            words = Words(mark.Text, size, FontWeights.SemiBold);
            width = words.WidthIncludingTrailingWhitespace;
            if (picture is { } most && width > most.Width - 2 * pad.X)
            {
                words.Trimming = TextTrimming.None; // no letters give way to dots
                words.MaxTextWidth = width = Math.Max(1, most.Width - 2 * pad.X);
            }
            width += 2 * pad.X;
            height = words.Height + 2 * pad.Y;
            if (picture is not { } fit || height <= fit.Height || size <= 6) break;
        }
        var left = words.FlowDirection == FlowDirection.RightToLeft ? mark.From.X - width : mark.From.X;
        var top = mark.From.Y;
        if (picture is { } inside)
        {
            left = Math.Clamp(left, 0, Math.Max(0, inside.Width - width));
            top = Math.Clamp(top, 0, Math.Max(0, inside.Height - height));
        }
        return (words, new Rect(left, top, width, height), pad);
    }

    private static FormattedText Words(string text, double size, FontWeight weight) =>
        new(text, CultureInfo.InvariantCulture, RightToLeft(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.White, 1);

    /// <summary>The direction of the first letter, as Unicode asks: Hebrew, Arabic and their relatives run right to left.</summary>
    internal static bool RightToLeft(string text)
    {
        foreach (var rune in text.EnumerateRunes())
            if (System.Text.Rune.IsLetter(rune))
                return rune.Value is (>= 0x0590 and <= 0x08FF) or (>= 0xFB1D and <= 0xFDFF) or (>= 0xFE70 and <= 0xFEFF)
                    or (>= 0x10800 and <= 0x10FFF) or (>= 0x1E800 and <= 0x1EFFF);
        return false;
    }

    private static bool Contains(CaptureMark mark, Point at, double unit, Size? picture)
    {
        switch (mark.Kind)
        {
            case MarkKind.Step: return (at - mark.From).Length <= StepRadius * unit;
            case MarkKind.Text: return !string.IsNullOrWhiteSpace(mark.Text) && Label(mark, unit, picture).Box.Contains(at);
            case MarkKind.Arrow:
                var along = mark.To - mark.From;
                var part = along.LengthSquared == 0 ? 0 : Math.Clamp((at - mark.From) * along / along.LengthSquared, 0, 1);
                return (at - (mark.From + along * part)).Length <= 10 * unit;
            default: return new Rect(mark.From, mark.To).Contains(at);
        }
    }
}
