using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// The drawings of the player looks. Each is drawn on a sheet 100 high (100 wide, the cassette 150) that is scaled to the asked size,
/// so the numbers below are the drawing itself (path texts are fixed texts: no region can change their decimal mark). Only small,
/// plain shapes move, all at <see cref="SpinFrameRate"/>.
/// </summary>
internal sealed partial class PlayerLookView
{
    // ---- Vinyl: a black record with the cover as its label; the tonearm comes down onto it and moves inwards with the song.
    private void BuildVinyl()
    {
        var sheet = Sheet();
        const double x = 46, y = 52, lifted = -19, inwards = 9;
        var turn = new RotateTransform(0, x, y);
        _movers.Add(on => Spin(turn, on, 2.4));
        Draw(sheet, Disc(x, y, 44), Radial("#FF2A2A30", "#FF101014", "#FF18181C"), Ui.Solid("#FF3C3D46"), 0.9);
        foreach (var groove in new[] { 40.5, 36.5, 32.5, 28.5, 24.5 }) Draw(sheet, Disc(x, y, groove), null, Ui.Solid("#1FFFFFFF"), 0.6);
        var record = Layer(sheet, turn);
        // Two soft lights: they show the record turning.
        foreach (var side in new[] { 30, 210 })
            for (var i = 0; i < 5; i++) Draw(record, Sector(x, y, 17, 43, side + i * 9, side + (i + 1) * 9), Ui.Solid(i is 0 or 4 ? "#0DFFFFFF" : i == 2 ? "#33FFFFFF" : "#1FFFFFFF"));
        Cover(record, x - 17, y - 17, 34, 34, 17);
        Draw(sheet, Disc(x, y, 17), null, Ui.Solid("#80000000"), 1);
        Draw(sheet, Disc(x, y, 2.2), Ui.Solid("#FFE8EAEE"), Ui.Solid("#FF101014"), 0.8);
        var swing = new RotateTransform(lifted, 88, 11);
        var arm = Layer(sheet, swing);
        var bar = Draw(arm, "M88,11 L86,44 L74.5,62", null, Ui.Solid("#FF5C606C"), 4.2);
        var shine = Draw(arm, "M88,11 L86,44 L74.5,62", null, Ui.Solid("#FFE4E6EC"), 2.6);
        bar.StrokeEndLineCap = shine.StrokeEndLineCap = PenLineCap.Round;
        Draw(arm, "M78.6,59.2 L73.2,55.7 L67,65 L72.4,68.6 Z", Ui.Solid("#FF2B2C33"), Ui.Solid("#FF8C929E"), 0.8);
        Draw(sheet, Disc(88, 11, 8), Radial("#FFFFFFFF", "#FFC4C8D0", "#FF7C828E"), Ui.Solid("#FF5C606C"), 0.8);
        Draw(sheet, Disc(88, 11, 3), Ui.Solid("#FF4A4D57"));
        _follow = played => { if (_posed == true) swing.Angle = played * inwards; };
        _pose = playing => Glide(swing, RotateTransform.AngleProperty, playing ? _progress * inwards : lifted, 520);
    }

    // ---- Cassette: a label with the cover, and a window onto two reels whose tape moves from the left one to the right one.
    private void BuildCassette()
    {
        var sheet = Sheet(150);
        Draw(sheet, Block(1, 2, 148, 96, 7), Linear(90, "#FF4C4D57", "#FF2B2C33", "#FF1E1F25"), Ui.Solid("#59FFFFFF"), 1);
        Draw(sheet, "M33,97.5 L39,80 H111 L117,97.5 Z", Linear(90, "#FF3C3D46", "#FF26272D"), Ui.Solid("#33FFFFFF"), 0.8);
        foreach (var hole in new[] { 52.0, 75, 98 }) Draw(sheet, Disc(hole, 89, 2.4), Ui.Solid("#FF0E0F12"));
        foreach (var corner in new[] { new Point(7.5, 91.5), new Point(142.5, 91.5) }) Draw(sheet, Disc(corner.X, corner.Y, 2.4), Radial("#FFB9BEC8", "#FF5C606C"));
        Draw(sheet, Block(9, 9, 132, 66, 4), Linear(90, "#FFF6F0E2", "#FFE4DAC4"));
        string[] stripes = ["#FFC0392B", "#FFE08A1E", "#FF2C7A7B"];
        for (var i = 0; i < stripes.Length; i++) Draw(sheet, Block(47, 15 + i * 8, 88, 4.6, 1), Ui.Solid(stripes[i]));
        Cover(sheet, 13, 12.5, 27, 27, 2);
        var glass = Block(24, 43, 102, 28, 14);
        Draw(sheet, glass, Ui.Solid("#FF15161B"));
        var inside = Layer(sheet);
        inside.Clip = glass; // a full pack is larger than the window, as on a real one
        var tape = Ui.Solid("#FF6B4630");
        double[] middles = [46, 104];
        var packs = new List<EllipseGeometry>();
        foreach (var x in middles)
        {
            var pack = new EllipseGeometry(new Point(x, 57), 12, 12); // not frozen: the tape on it grows or shrinks
            packs.Add(pack);
            Draw(inside, pack, tape, Ui.Solid("#FF9A7050"), 0.8);
        }
        foreach (var x in middles)
        {
            var turn = new RotateTransform(0, x, 57);
            var seconds = x < 75 ? 3.2 : 2.6;
            _movers.Add(on => Spin(turn, on, seconds, reverse: true));
            var hub = Layer(sheet, turn);
            Draw(hub, Hole(Disc(x, 57, 9.5), Disc(x, 57, 6)), Ui.Solid("#FFF1F2F5"), Ui.Solid("#FF8C929E"), 0.6);
            for (var i = 0; i < 6; i++) Draw(hub, new LineGeometry(Around(x, 57, 6.6, i * 60), Around(x, 57, 3.6, i * 60)), null, Ui.Solid("#FFF1F2F5"), 2);
        }
        Draw(sheet, glass, null, Ui.Solid("#FF8C8471"), 1.2);
        _follow = played =>
        {
            var (left, right) = PlayerLooks.TapePacks(played, 12, 32);
            packs[0].RadiusX = packs[0].RadiusY = left;
            packs[1].RadiusX = packs[1].RadiusY = right;
        };
    }

    // ---- CD: a jewel case with the cover; the disc slides out and turns while the song plays.
    private void BuildCd()
    {
        var sheet = Sheet();
        var slide = new TranslateTransform(-17, 0);
        _pose = playing => Glide(slide, TranslateTransform.XProperty, playing ? 0 : -17, 520);
        var disc = Layer(sheet, slide);
        const double x = 63, y = 50;
        var ring = Hole(Disc(x, y, 35.5), Disc(x, y, 5));
        Draw(disc, ring, Radial("#FFF4F6FA", "#FFDDE2EA", "#FFB9C1CE", "#FFE6EAF0"));
        var turn = new RotateTransform(0, x, y);
        _movers.Add(on => Spin(turn, on, 2.8));
        var sheen = Layer(disc, turn);
        // The rainbow of a data side, as two opposite fans.
        string[] rainbow = ["#66FF4F6D", "#7AFF9F43", "#80FFE75A", "#7A53E09A", "#804CB4FF", "#66A878FF"];
        for (var i = 0; i < rainbow.Length; i++)
            foreach (var side in new[] { 0, 180 })
                Draw(sheen, Sector(x, y, 11, 34, side + i * 11, side + (i + 1) * 11), Ui.Solid(rainbow[i]));
        foreach (var side in new[] { 104, 284 }) Draw(sheen, Sector(x, y, 11, 34, side, side + 26), Ui.Solid("#8CFFFFFF"));
        Draw(disc, Hole(Disc(x, y, 11), Disc(x, y, 5)), Ui.Solid("#C8D3D9E2"), Ui.Solid("#66707A88"), 0.8);
        Draw(disc, ring, null, Ui.Solid("#7A5C6675"), 0.9);
        // The case, over the disc.
        Draw(sheet, Block(1.5, 12, 75, 76, 2.5), Ui.Solid("#FF1C1D22"));
        Cover(sheet, 10, 14, 64.5, 72, 1);
        Draw(sheet, Block(1.5, 12, 7.5, 76, 2.5), Linear(0, "#FF0E0F12", "#FF3B3D46", "#FF17181C"));
        Draw(sheet, "M3.5,18 H7 M3.5,22 H7 M3.5,26 H7 M3.5,74 H7 M3.5,78 H7 M3.5,82 H7", null, Ui.Solid("#59FFFFFF"), 1.1);
        Draw(sheet, "M26,14 H50 L22,86 H10 V55 Z", Linear(45, "#4DFFFFFF", "#14FFFFFF"));
        Draw(sheet, "M56,14 H62 L34,86 H28 Z", Ui.Solid("#1FFFFFFF"));
        Draw(sheet, "M20,14 A4,4 0 0 0 28,14 Z M56,14 A4,4 0 0 0 64,14 Z M20,86 A4,4 0 0 1 28,86 Z M56,86 A4,4 0 0 1 64,86 Z", Ui.Solid("#80FFFFFF"));
        Draw(sheet, Block(1.5, 12, 75, 76, 2.5), null, Ui.Solid("#8CFFFFFF"), 1);
    }

    // ---- Radio: a wooden cathedral radio. The cover is behind the fretwork, the dial's needle follows the song, the lamp glows.
    private void BuildRadio()
    {
        var sheet = Sheet();
        const string cabinet = "M8,93 V44 A42,42 0 0 1 92,44 V93 Z";
        Draw(sheet, cabinet, Linear(0, "#FF6B3C1E", "#FFA9683A", "#FF8A5029", "#FF56301A"));
        Draw(sheet, "M16,93 V44 A34,34 0 0 1 84,44 V93 M11,60 V93 M89,60 V93", null, Ui.Solid("#24200A00"), 1.2);
        Draw(sheet, "M11.5,92 V44 A38.5,38.5 0 0 1 88.5,44 V92", null, Ui.Solid("#80F2C58A"), 1);
        Draw(sheet, cabinet, null, Ui.Solid("#FF3A1F10"), 1.2);
        Draw(sheet, Block(4, 92, 92, 6, 2), Linear(90, "#FF9A5C31", "#FF4A2814"), Ui.Solid("#FF3A1F10"), 0.8);
        // The warm light around the speaker.
        var lamp = Layer(sheet);
        var halo = Draw(lamp, Disc(50, 38, 35), Radial("#00FFB040", "#00FFB040", "#00FFB040", "#E6FFB84D", "#00FFB040"));
        Swing(halo, OpacityProperty, 2.6, null, 0.45, 1, 0.6, 0.9);
        Draw(sheet, Disc(50, 38, 27.5), Linear(90, "#FF4A2814", "#FFD79A5C"));
        Cover(sheet, 25, 13, 50, 50, 25);
        var wood = Ui.Solid("#FF7A4522");
        Draw(sheet, "M50,13 V63 M50,38 C40,34 36,26 37,17 M50,38 C60,34 64,26 63,17 M50,38 C40,42 36,50 37,59 M50,38 C60,42 64,50 63,59", null, wood, 2.2);
        Draw(sheet, Disc(50, 38, 3.4), wood, Ui.Solid("#80F2C58A"), 0.7);
        Draw(sheet, Disc(50, 38, 25), null, Ui.Solid("#FF3A1F10"), 1.4);
        // The dial.
        Draw(sheet, Block(18, 69, 64, 11.5, 3), Ui.Solid("#FF3A2A18"), Ui.Solid("#FFD9AC6B"), 1.2);
        var light = Draw(sheet, Block(19, 70, 62, 9.5, 2.4), Linear(90, "#FFFFF0B8", "#FFFFC85A"));
        Draw(sheet, "M23,70.5 V74 M29,70.5 V72.5 M35,70.5 V74 M41,70.5 V72.5 M47,70.5 V74 M53,70.5 V72.5 M59,70.5 V74 M65,70.5 V72.5 M71,70.5 V74 M77,70.5 V72.5 M23,77 H77", null, Ui.Solid("#FF5A3414"), 0.9);
        var needle = new TranslateTransform();
        Draw(Layer(sheet, needle), "M23,70.5 V79", null, Ui.Solid("#FFE0301E"), 1.7);
        _follow = played => needle.X = played * 54;
        // Two knobs and, between them, the tuning eye: its shadow opens and closes with the music.
        foreach (var x in new[] { 30.0, 70 })
        {
            Draw(sheet, Disc(x, 86.5, 4.8), Radial("#FFF6DFA8", "#FFC08A3E", "#FF6B4218"), Ui.Solid("#FF3A1F10"), 0.7);
            Draw(sheet, new LineGeometry(new Point(x, 86.5), new Point(x + 2, 83)), null, Ui.Solid("#FF3A1F10"), 1.1);
        }
        Draw(sheet, Disc(50, 86.5, 4.8), Ui.Solid("#FF10140C"), Ui.Solid("#FFD9AC6B"), 0.9);
        var eye = Draw(sheet, Disc(50, 86.5, 3.9), Radial("#FF1B3A12", "#FF7CFF5A", "#FF46D92E"));
        var shadow = new ScaleTransform(1, 1, 50, 86.5);
        var lid = Draw(sheet, "M50,86.5 L46.6,90.4 H53.4 Z", Ui.Solid("#FF10140C"));
        lid.RenderTransform = shadow;
        Swing(shadow, ScaleTransform.ScaleXProperty, 1.9, null, 1, 0.3, 0.8, 0.15, 0.6);
        lamp.Opacity = 0;
        light.Opacity = eye.Opacity = 0.35;
        _pose = playing =>
        {
            Glide(lamp, OpacityProperty, playing ? 1 : 0);
            Glide(light, OpacityProperty, playing ? 1 : 0.35);
            Glide(eye, OpacityProperty, playing ? 1 : 0.35);
        };
    }

    // ---- Equalizer: the cover behind rising bars of lights, with the song's progress along the bottom.
    private void BuildEqualizer()
    {
        var sheet = Sheet();
        Cover(sheet, 0, 0, 100, 100, 12);
        Draw(sheet, Block(0, 0, 100, 100, 12), Linear(90, "#26000000", "#99000000", "#E0000000", "#F2000000"));
        var bars = Layer(sheet);
        var rows = new GeometryGroup();
        for (var row = 0; row < 12; row++) rows.Children.Add(Block(0, 82.4 - row * 5.2, 100, 3.6, 0));
        rows.Freeze();
        bars.Clip = rows; // the dark gaps make lights out of plain bars
        _pose = Bars(bars, 9, 8, 84, 86, 62, 3, Linear(90, "#FFFFFFFF", Hex(Accent), Hex(Accent)), 0.12);
        ProgressLine(sheet, 8, 92, 84, 2.6, Ui.Solid("#4DFFFFFF"), Ui.Solid("#FFFFFFFF"));
        Draw(sheet, Block(0.5, 0.5, 99, 99, 11.5), null, Ui.Solid("#33FFFFFF"), 1);
    }

    // ---- Wave ring: a round cover, the song's progress as a ring around it, and sound rays that breathe in three groups.
    private void BuildWave()
    {
        var sheet = Sheet();
        const int count = 48, groups = 3;
        var reach = new ScaleTransform(0.76, 0.76, 50, 50);
        _pose = playing =>
        {
            Glide(reach, ScaleTransform.ScaleXProperty, playing ? 1 : 0.76);
            Glide(reach, ScaleTransform.ScaleYProperty, playing ? 1 : 0.76);
        };
        var rays = Layer(sheet, reach);
        var strong = Ui.Solid(Hex(Accent));
        for (var group = 0; group < groups; group++)
        {
            var lines = new StreamGeometry();
            using (var pen = lines.Open())
                for (var i = group; i < count; i += groups)
                {
                    var length = 0.25 + 0.75 * Math.Abs(Math.Sin(i * 1.7) * Math.Cos(i * 0.6 + 0.8));
                    pen.BeginFigure(Around(50, 50, 30, i * 360.0 / count), false, false);
                    pen.LineTo(Around(50, 50, 38 + 10.5 * length, i * 360.0 / count), true, false);
                }
            var breath = new ScaleTransform(1, 1, 50, 50);
            var ray = Draw(rays, lines, null, strong, 2.4);
            ray.StrokeStartLineCap = ray.StrokeEndLineCap = PenLineCap.Round;
            ray.RenderTransform = breath;
            foreach (var way in BothWays) Swing(breath, way, 1.5 + group * 0.45, null, 1, 0.84, 0.95, 0.8, 0.9);
        }
        Draw(sheet, Disc(50, 50, 34), Ui.Solid("#FF15161B"));
        Cover(sheet, 20.5, 20.5, 59, 59, 29.5);
        const double radius = 31.8, thick = 2.6;
        Draw(sheet, Disc(50, 50, radius), null, Ui.Solid("#40FFFFFF"), thick);
        var played = Draw(sheet, Disc(50, 50, radius), null, Brushes.White, thick);
        played.RenderTransform = new RotateTransform(-90, 50, 50);
        _follow = part => played.StrokeDashArray = [part * 2 * Math.PI * radius / thick, 1000];
    }

    // ---- Gramophone: a brass horn over a wooden box with the cover as its plate; the record turns and the horn sounds.
    private void BuildGramophone()
    {
        var sheet = Sheet();
        // Sound from the horn, only while playing.
        var sound = Layer(sheet);
        sound.Opacity = 0;
        string[] arcs = ["M17,17 A24,24 0 0 0 17,43", "M10,11 A34,34 0 0 0 10,49"];
        for (var i = 0; i < arcs.Length; i++)
        {
            var arc = Draw(sound, arcs[i], null, Ui.Solid(Hex(Accent)), 2.6);
            arc.StrokeStartLineCap = arc.StrokeEndLineCap = PenLineCap.Round;
            Swing(arc, OpacityProperty, 1.6, null, i == 0 ? [1, 0.25] : [0.2, 0.9]);
        }
        _pose = playing => Glide(sound, OpacityProperty, playing ? 1 : 0);
        // The box.
        Draw(sheet, Block(15, 66, 70, 26, 2), Linear(0, "#FF5B3119", "#FF9C5F34", "#FF7B4624", "#FF4C2813"), Ui.Solid("#FF33190C"), 1);
        Draw(sheet, Block(10, 91, 80, 6, 2), Linear(90, "#FFA3653A", "#FF4A2814"), Ui.Solid("#FF33190C"), 0.8);
        Draw(sheet, Block(11, 62.5, 78, 5.5, 2), Linear(90, "#FFB4754A", "#FF5E351C"), Ui.Solid("#FF33190C"), 0.8);
        Draw(sheet, Block(37.5, 68, 25, 23, 1.5), Linear(45, "#FFF7DF9A", "#FFB07A28", "#FFF0CC78"));
        Cover(sheet, 39, 69.3, 22, 20.4, 0.8);
        Draw(sheet, "M85,79 H94 V72", null, Ui.Solid("#FFD0A048"), 2);
        Draw(sheet, Disc(94, 71, 2.6), Ui.Solid("#FF2A1609"), Ui.Solid("#80F2C58A"), 0.6);
        // The record, lying flat: a circle turning inside a squeezed layer.
        const double x = 41, y = 59.5;
        Draw(sheet, new EllipseGeometry(new Point(x, y + 1.4), 27, 6.8), Ui.Solid("#FF2B2C32"));
        var flat = Layer(sheet, new ScaleTransform(1, 0.25, x, y));
        Draw(flat, Disc(x, y, 27), Ui.Solid("#FF0E0E12"), Ui.Solid("#FF4A4B55"), 1);
        Draw(flat, Disc(x, y, 20), null, Ui.Solid("#33FFFFFF"), 1);
        var turn = new RotateTransform(0, x, y);
        _movers.Add(on => Spin(turn, on, 2.4));
        var record = Layer(flat, turn);
        foreach (var side in new[] { 20, 200 }) Draw(record, Sector(x, y, 10, 26, side, side + 38), Ui.Solid("#73FFFFFF"));
        Draw(flat, Disc(x, y, 9), Ui.Solid(Hex(Accent)));
        // The horn: its neck comes from behind the box, the flower-shaped bell looks at us.
        Draw(sheet, "M88,64 C99,42 86,24 58,22 L56,38 C76,38 85,48 80,64 Z", Linear(0, "#FF8E5E1C", "#FFF3CF78", "#FF9A6820"), Ui.Solid("#FF5E3A0C"), 0.8);
        Draw(sheet, "M82,57 L62,56", null, Ui.Solid("#FFD9D9DE"), 2);
        Draw(sheet, Disc(61, 56.5, 3.2), Radial("#FFFFFFFF", "#FF9A9AA4"), Ui.Solid("#FF4A4B55"), 0.6);
        var sway = new ScaleTransform(1, 1, 60, 32);
        foreach (var way in BothWays) Swing(sway, way, 1.6, 1, 1, 1.045);
        var bell = Layer(sheet, sway);
        const int petals = 9;
        var flower = new StreamGeometry();
        var folds = new StreamGeometry();
        using (var pen = flower.Open())
        {
            pen.BeginFigure(Around(49, 30, 26, 0), true, true);
            for (var i = 1; i <= petals; i++) pen.ArcTo(Around(49, 30, 26, i * 360.0 / petals), new Size(10.5, 10.5), 0, false, SweepDirection.Clockwise, true, true);
        }
        using (var pen = folds.Open())
            for (var i = 0; i < petals; i++)
            {
                pen.BeginFigure(Around(49, 30, 7, i * 360.0 / petals), false, false);
                pen.LineTo(Around(49, 30, 26, i * 360.0 / petals), true, false);
            }
        Draw(bell, flower, Radial("#FF2A1604", "#FF6E430F", "#FFC98F30", "#FFF6D581", "#FFFFF0B8", "#FFC08A2E"), Ui.Solid("#FF6E430F"), 1);
        Draw(bell, folds, null, Ui.Solid("#59704510"), 1);
        Draw(bell, Disc(49, 30, 7), Radial("#FF120900", "#FF3A2208"), Ui.Solid("#FF8A5A18"), 0.8);
    }

    // ---- Reel-to-reel: two metal reels whose tape follows the song, over the cover and two needles that beat.
    private void BuildReels()
    {
        var sheet = Sheet();
        Draw(sheet, Block(1, 1, 98, 98, 8), Linear(90, "#FF4A4D57", "#FF2B2D34", "#FF1D1E24"));
        Draw(sheet, Block(1, 1, 98, 98, 8), null, Ui.Solid("#66FFFFFF"), 1);
        Draw(sheet, Block(4, 61.5, 92, 34, 5), Linear(90, "#FFD6D9DF", "#FFA6ABB5"));
        var tape = Ui.Solid("#FF6B4630");
        Draw(sheet, "M7,38 L24,57 H76 L93,38", null, tape, 1.5);
        var packs = new List<EllipseGeometry>();
        foreach (var x in new[] { 26.5, 73.5 })
        {
            Draw(sheet, Disc(x, 28, 23), Ui.Solid("#FF14151A"));
            var pack = new EllipseGeometry(new Point(x, 28), 10, 10); // not frozen: the tape on it grows or shrinks
            packs.Add(pack);
            Draw(sheet, pack, tape, Ui.Solid("#FF8A6044"), 0.6);
            var turn = new RotateTransform(0, x, 28);
            var seconds = x < 50 ? 3.6 : 3;
            _movers.Add(on => Spin(turn, on, seconds, reverse: true));
            var reel = Layer(sheet, turn);
            var flange = new GeometryGroup { FillRule = FillRule.EvenOdd };
            flange.Children.Add(Disc(x, 28, 23));
            for (var i = 0; i < 3; i++) flange.Children.Add(Sector(x, 28, 8.5, 19.5, i * 120 + 18, i * 120 + 102));
            Draw(reel, flange, Linear(45, "#FFFFFFFF", "#FFB9BEC8", "#FFEFF1F5", "#FF9CA2AE"), Ui.Solid("#FF6E7480"), 0.7);
            Draw(reel, Disc(x, 28, 5.6), Ui.Solid("#FF25262C"), Ui.Solid("#FF8C929E"), 0.8);
            for (var i = 0; i < 3; i++) Draw(reel, new LineGeometry(Around(x, 28, 1.5, i * 120), Around(x, 28, 5, i * 120)), null, Ui.Solid("#FFE8EAEE"), 1.5);
        }
        _follow = played =>
        {
            var (left, right) = PlayerLooks.TapePacks(played, 11, 19);
            packs[0].RadiusX = packs[0].RadiusY = left;
            packs[1].RadiusX = packs[1].RadiusY = right;
        };
        foreach (var x in new[] { 24.0, 76 }) Draw(sheet, Disc(x, 56, 2.6), Radial("#FFFFFFFF", "#FF8C929E"), Ui.Solid("#FF3A3C44"), 0.6);
        Draw(sheet, Block(41, 51.5, 18, 8.5, 1.6), Linear(90, "#FFF4F5F8", "#FF8C929E"), Ui.Solid("#FF3A3C44"), 0.7);
        Draw(sheet, "M47,52 V59.5 M53,52 V59.5", null, Ui.Solid("#FF3A3C44"), 1);
        // Below: the cover, the two meters and the keys (the first one lights up).
        Draw(sheet, Block(6.5, 64, 29, 29, 2), Ui.Solid("#FF2B2D34"));
        Cover(sheet, 7.5, 65, 27, 27, 1.4);
        var lights = new List<Path>();
        for (var i = 0; i < 2; i++)
        {
            var x = 39.5 + i * 27.5;
            Draw(sheet, Block(x, 64, 25.5, 18, 2), Ui.Solid("#FF6A5B38"), Ui.Solid("#FF2B2D34"), 1);
            lights.Add(Draw(sheet, Block(x, 64, 25.5, 18, 2), Radial("#FFFFF6D2", "#FFFFE08A"), Ui.Solid("#FF2B2D34"), 1));
            var middle = x + 12.75;
            Draw(sheet, Sector(middle, 82, 13, 13.8, -42, 14), Ui.Solid("#FF2B2D34"));
            Draw(sheet, Sector(middle, 82, 12.6, 14.6, 14, 42), Ui.Solid("#FFD93A2B"));
            var beat = new RotateTransform(-40, middle, 81.5);
            Draw(Layer(sheet, beat), new LineGeometry(new Point(middle, 81.5), new Point(middle, 67)), null, Ui.Solid("#FF1A1A1E"), 1.3);
            Swing(beat, RotateTransform.AngleProperty, 1.7 + i * 0.4, -40, i == 0 ? [-22, 6, -10, 20, -4] : [-6, 16, -20, 8, 24, -12]);
        }
        for (var i = 0; i < 5; i++) Draw(sheet, Block(39.5 + i * 10.8, 85.5, 9.6, 7, 1.4), Linear(90, "#FF4A4D57", "#FF25262C"));
        lights.Add(Draw(sheet, Block(39.5, 85.5, 9.6, 7, 1.4), Ui.Solid("#FF35C759")));
        foreach (var light in lights) light.Opacity = 0;
        _pose = playing => { foreach (var light in lights) Glide(light, OpacityProperty, playing ? 1 : 0); };
    }

    // ---- MP3 player: a pocket player in the cover's colour, the cover on its screen and a glint running round its wheel.
    private void BuildMp3()
    {
        var sheet = Sheet();
        var body = Block(19, 1.5, 62, 97, 10);
        Draw(sheet, body, Linear(20, Hex(Mix(Accent, Colors.White, 0.35)), Hex(Accent), Hex(Mix(Accent, Colors.Black, 0.35))));
        Draw(sheet, Block(20.2, 2.7, 59.6, 94.6, 9), null, Ui.Solid("#80FFFFFF"), 0.9);
        Draw(sheet, body, null, Ui.Solid("#8C000000"), 0.8);
        Draw(sheet, Block(25, 7, 50, 46, 3.5), Ui.Solid("#FF0C0D10"));
        Cover(sheet, 26.5, 8.5, 47, 43, 2.4);
        Draw(sheet, Block(26.5, 8.5, 47, 43, 2.4), Linear(90, "#00000000", "#00000000", "#D9000000"));
        _pose = Bars(Layer(sheet), 4, 59, 11, 43.5, 13, 0.8, Brushes.White, 0.15);
        ProgressLine(sheet, 30, 46.2, 40, 2, Ui.Solid("#66FFFFFF"), Brushes.White);
        Draw(sheet, "M27,8.5 H52 L36,51.5 H26.5 V10 Z", Linear(45, "#33FFFFFF", "#08FFFFFF"));
        // The wheel.
        const double x = 50, y = 75;
        Draw(sheet, Disc(x, y, 18.5), Linear(90, "#FFFFFFFF", "#FFDDE0E6"), Ui.Solid("#59000000"), 0.7);
        var turn = new RotateTransform(0, x, y);
        _movers.Add(on => Spin(turn, on, 4));
        var glint = Layer(sheet, turn);
        for (var i = 0; i < 5; i++) Draw(glint, Sector(x, y, 8, 18, i * 16, (i + 1) * 16), Ui.Solid(Hex(Color.FromArgb((byte)(0x18 + i * 0x24), Accent.R, Accent.G, Accent.B))));
        var ink = Ui.Solid("#FF6C7280");
        Draw(sheet, "M46.5,61 H53.5 M46.5,63.4 H53.5", null, ink, 1.2);
        Draw(sheet, "M38.5,72.8 V77.2 L35.6,75 Z M35.4,72.8 V77.2 M61.5,72.8 V77.2 L64.4,75 Z M64.6,72.8 V77.2 M46.8,86.4 V90.4 L49.8,88.4 Z", ink, ink, 0.8);
        Draw(sheet, "M51.4,86.4 V90.4 M53.6,86.4 V90.4", null, ink, 1.2);
        Draw(sheet, Disc(x, y, 7.4), Linear(90, Hex(Mix(Accent, Colors.Black, 0.2)), Hex(Mix(Accent, Colors.White, 0.25))), Ui.Solid("#4D000000"), 0.7);
    }

    // ---- What the drawings share ----

    /// <summary>The colour the look takes from the cover (a soft blue without one).</summary>
    private Color Accent { get; set; }

    /// <summary>A sheet 100 high, shown at the view's size.</summary>
    private Canvas Sheet(double width = 100)
    {
        Accent = PlayerLooks.Bright(_cover is BitmapSource cover ? MediaWidget.CoverColor(cover) : Color.FromRgb(0x3E, 0x5E, 0x92));
        var sheet = new Canvas { Width = width, Height = 100 };
        Children.Add(new Viewbox { MaxWidth = _size * width / 100, MaxHeight = _size, Child = sheet });
        return sheet;
    }

    private static Canvas Layer(Panel host, Transform? transform = null)
    {
        var layer = new Canvas();
        if (transform is not null) layer.RenderTransform = transform;
        host.Children.Add(layer);
        return layer;
    }

    private static Path Draw(Panel host, string data, Brush? fill, Brush? line = null, double thickness = 0) => Draw(host, Geometry.Parse(data), fill, line, thickness);

    private static Path Draw(Panel host, Geometry data, Brush? fill, Brush? line = null, double thickness = 0)
    {
        var path = new Path { Data = data, Fill = fill, Stroke = line, StrokeThickness = thickness, StrokeLineJoin = PenLineJoin.Round };
        host.Children.Add(path);
        return path;
    }

    /// <summary>The cover; without one a tinted plate with a note, which also shows on light bodies.</summary>
    private void Cover(Panel host, double x, double y, double width, double height, double radius)
    {
        Draw(host, Block(x, y, width, height, radius), _cover is null ? Ui.Diagonal(Mix(Accent, Colors.Black, 0.35), Mix(Accent, Colors.Black, 0.72)) : CoverBrush());
        if (_cover is not null) return;
        var size = Math.Min(width, height) * 0.42;
        var note = Ui.Icon("IconMusic", size, Ui.WhiteSoft);
        Canvas.SetLeft(note, x + (width - size) / 2);
        Canvas.SetTop(note, y + (height - size) / 2);
        host.Children.Add(note);
    }

    /// <summary>Bars that jump, each at its own beat. The result lowers all of them to the resting height (paused) or raises them.</summary>
    private Action<bool> Bars(Panel host, int count, double left, double width, double bottom, double height, double gap, Brush fill, double rest)
    {
        var level = new ScaleTransform(1, rest, 0, bottom);
        var group = Layer(host, level);
        var each = (width + gap) / count - gap;
        for (var i = 0; i < count; i++)
        {
            double Height(int beat) => 0.25 + 0.75 * Math.Abs(Math.Sin(i * 1.9 + beat * 2.3 + 0.7));
            var jump = new ScaleTransform(1, Height(0), 0, bottom);
            Draw(group, Block(left + i * (each + gap), bottom - height, each, height, 0), fill).RenderTransform = jump;
            Swing(jump, ScaleTransform.ScaleYProperty, 1.5 + i % 4 * 0.35, null, Height(0), Height(1), Height(2), Height(3), Height(4));
        }
        return playing => Glide(level, ScaleTransform.ScaleYProperty, playing ? 1 : rest);
    }

    /// <summary>A thin line that fills up with the song.</summary>
    private void ProgressLine(Panel host, double x, double y, double width, double height, Brush back, Brush front)
    {
        Draw(host, Block(x, y, width, height, height / 2), back);
        var line = new RectangleGeometry(new Rect(x, y, 0, height), height / 2, height / 2);
        Draw(host, line, front);
        _follow = played => line.Rect = new Rect(x, y, width * played, height);
    }

    private static readonly DependencyProperty[] BothWays = [ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty];

    private static T Frozen<T>(T item) where T : Freezable { item.Freeze(); return item; }

    private static Geometry Disc(double x, double y, double radius) => Frozen(new EllipseGeometry(new Point(x, y), radius, radius));

    private static Geometry Block(double x, double y, double width, double height, double radius) => Frozen(new RectangleGeometry(new Rect(x, y, width, height), radius, radius));

    private static Geometry Hole(Geometry outside, Geometry inside) => Frozen(new GeometryGroup { FillRule = FillRule.EvenOdd, Children = { outside, inside } });

    /// <summary>The point at an angle (0 is up, clockwise) and a distance from a middle.</summary>
    private static Point Around(double x, double y, double radius, double degrees) =>
        new(x + radius * Math.Sin(degrees * Math.PI / 180), y - radius * Math.Cos(degrees * Math.PI / 180));

    /// <summary>A piece of a ring between two angles.</summary>
    private static Geometry Sector(double x, double y, double inner, double outer, double from, double to)
    {
        var piece = new StreamGeometry();
        using (var pen = piece.Open())
        {
            pen.BeginFigure(Around(x, y, inner, from), true, true);
            pen.LineTo(Around(x, y, outer, from), true, false);
            pen.ArcTo(Around(x, y, outer, to), new Size(outer, outer), 0, to - from > 180, SweepDirection.Clockwise, true, false);
            pen.LineTo(Around(x, y, inner, to), true, false);
            pen.ArcTo(Around(x, y, inner, from), new Size(inner, inner), 0, to - from > 180, SweepDirection.Counterclockwise, true, false);
        }
        return Frozen(piece);
    }

    private static GradientStopCollection Stops(string[] colors) =>
        new(colors.Select((color, i) => new GradientStop((Color)ColorConverter.ConvertFromString(color), (double)i / (colors.Length - 1))));

    private static Brush Linear(double angle, params string[] colors) => Frozen(new LinearGradientBrush(Stops(colors), angle));

    private static Brush Radial(params string[] colors) => Frozen(new RadialGradientBrush(Stops(colors)));

    private static string Hex(Color color) => color.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static Color Mix(Color color, Color with, double part) => Color.FromRgb(
        (byte)(color.R + (with.R - color.R) * part), (byte)(color.G + (with.G - color.G) * part), (byte)(color.B + (with.B - color.B) * part));
}
