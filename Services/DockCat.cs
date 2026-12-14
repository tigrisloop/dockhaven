using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Dockhaven.Services;

/// <summary>
/// The 3D dock cat. Made of a few soft shapes so ears, paws and tail still read at 24 px: a round head with tall
/// ears, a chunky body, short legs with pale paws and a thick tail with a dark tip. <see cref="Show"/> turns what
/// <see cref="CatBrain"/> decided into joint angles and blends from the last pose, so nothing snaps.
/// </summary>
internal sealed class DockCat
{
    private sealed record Joints
    {
        public double Pitch, Lift, Crouch = 1, Nod, Turn, Tilt, EarL, EarR, Blink, Wide = 1, PawL, PawR, Hind, TailSide, TailUp, Walk;

        internal Joints Blend(Joints to, double k) => new()
        {
            Pitch = Mix(Pitch, to.Pitch, k), Lift = Mix(Lift, to.Lift, k), Crouch = Mix(Crouch, to.Crouch, k), Nod = Mix(Nod, to.Nod, k),
            Turn = Mix(Turn, to.Turn, k), Tilt = Mix(Tilt, to.Tilt, k), EarL = Mix(EarL, to.EarL, k), EarR = Mix(EarR, to.EarR, k),
            Blink = Mix(Blink, to.Blink, k), Wide = Mix(Wide, to.Wide, k), PawL = Mix(PawL, to.PawL, k), PawR = Mix(PawR, to.PawR, k),
            Hind = Mix(Hind, to.Hind, k), TailSide = Mix(TailSide, to.TailSide, k), TailUp = Mix(TailUp, to.TailUp, k), Walk = Mix(Walk, to.Walk, k)
        };

        private static double Mix(double a, double b, double k) => a + (b - a) * k;
    }

    private static readonly MeshGeometry3D Sphere = MakeSphere();
    private readonly AxisAngleRotation3D[] _legs = new AxisAngleRotation3D[4];
    private readonly AxisAngleRotation3D[] _legFold = new AxisAngleRotation3D[4];
    private readonly AxisAngleRotation3D _turn = new(new Vector3D(0, 1, 0), 0);
    private readonly AxisAngleRotation3D _pitch = new(new Vector3D(0, 0, 1), 0);
    private readonly AxisAngleRotation3D _nod = new(new Vector3D(0, 0, 1), 0);
    private readonly AxisAngleRotation3D _headTurn = new(new Vector3D(0, 1, 0), 0);
    private readonly AxisAngleRotation3D _tilt = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _earLeft = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _earRight = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _tailSide = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _tailUp = new(new Vector3D(0, 0, 1), 0);
    private readonly TranslateTransform3D _lift = new();
    private readonly ScaleTransform3D _crouch = new(1, 1, 1, 0, -0.5, 0);
    private readonly ScaleTransform3D[] _eyes = [new(1, 1, 1, 0.90, 0.38, -0.26), new(1, 1, 1, 0.90, 0.38, 0.26)];
    private readonly SolidColorBrush _body = new(), _light = new(), _dark = new(), _eyeBrush = new();
    private Joints _pose = new();
    private double _stride, _heading = -16, _lastNow = double.NaN;

    internal Viewport3D View { get; } = new();

    internal CatCoat Coat { get; private set; }

    internal DockCat(CatCoat coat = CatCoat.Ginger)
    {
        SetCoat(coat);
        var body = new Model3DGroup { Transform = new RotateTransform3D(_turn) };
        // Everything the cat is made of sits in one group that pitches (sitting, stretching) and bobs (hopping, breathing).
        var frame = new Model3DGroup();
        var rig = new Transform3DGroup();
        rig.Children.Add(_crouch);
        rig.Children.Add(new RotateTransform3D(_pitch, -0.5, -0.5, 0));
        rig.Children.Add(_lift);
        frame.Transform = rig;
        var bodyMaterial = new DiffuseMaterial(_body);
        var lightMaterial = new DiffuseMaterial(_light);
        var darkMaterial = new DiffuseMaterial(_dark);
        var eyeMaterial = new DiffuseMaterial(_eyeBrush);

        Add(frame, bodyMaterial, 0, 0.07, 0, 0.74, 0.35, 0.37);
        Add(frame, lightMaterial, 0.42, -0.02, 0, 0.40, 0.31, 0.33);

        var head = new Model3DGroup();
        var headRig = new Transform3DGroup();
        headRig.Children.Add(new RotateTransform3D(_tilt, 0.62, 0.3, 0));
        headRig.Children.Add(new RotateTransform3D(_headTurn, 0.62, 0.3, 0));
        headRig.Children.Add(new RotateTransform3D(_nod, 0.55, 0.2, 0));
        head.Transform = headRig;
        Add(head, bodyMaterial, 0.70, 0.36, 0, 0.42, 0.38, 0.40);
        Add(head, lightMaterial, 1.02, 0.25, 0, 0.21, 0.15, 0.25);
        Add(head, darkMaterial, 1.19, 0.30, 0, 0.07, 0.055, 0.09);
        var earPivot = new[] { _earLeft, _earRight };
        for (var i = 0; i < 2; i++)
        {
            var side = i == 0 ? -1 : 1;
            var ear = new MeshGeometry3D
            {
                Positions = [new(0.46, 0.50, side * 0.36), new(0.90, 0.52, side * 0.26), new(0.66, 1.10, side * 0.31), new(0.58, 0.58, side * 0.10)],
                TriangleIndices = [0, 1, 2, 0, 2, 3, 1, 3, 2, 0, 3, 1]
            };
            var tip = new MeshGeometry3D
            {
                Positions = [new(0.57, 0.88, side * 0.33), new(0.77, 0.89, side * 0.29), new(0.66, 1.10, side * 0.31), new(0.65, 0.90, side * 0.20)],
                TriangleIndices = [0, 1, 2, 0, 2, 3, 1, 3, 2, 0, 3, 1]
            };
            var group = new Model3DGroup { Transform = new RotateTransform3D(earPivot[i], 0.66, 0.5, side * 0.28) };
            group.Children.Add(new GeometryModel3D(ear, bodyMaterial) { BackMaterial = bodyMaterial });
            group.Children.Add(new GeometryModel3D(tip, darkMaterial) { BackMaterial = darkMaterial });
            head.Children.Add(group);
            var eye = new Model3DGroup { Transform = _eyes[i] };
            Add(eye, eyeMaterial, 0.90, 0.38, side * 0.26, 0.07, 0.09, 0.05);
            head.Children.Add(eye);
        }
        frame.Children.Add(head);

        for (var i = 0; i < _legs.Length; i++)
        {
            var x = i < 2 ? 0.44 : -0.46;
            var z = i % 2 == 0 ? 0.24 : -0.24;
            _legs[i] = new AxisAngleRotation3D(new Vector3D(0, 0, 1), 0);
            _legFold[i] = new AxisAngleRotation3D(new Vector3D(0, 0, 1), 0);
            var leg = new Model3DGroup();
            var legRig = new Transform3DGroup();
            legRig.Children.Add(new RotateTransform3D(_legFold[i], x, -0.04, z));
            legRig.Children.Add(new RotateTransform3D(_legs[i], x, -0.04, z));
            leg.Transform = legRig;
            Add(leg, bodyMaterial, x, -0.22, z, 0.14, 0.27, 0.13);
            Add(leg, lightMaterial, x + 0.07, -0.47, z, 0.19, 0.11, 0.15);
            frame.Children.Add(leg);
        }

        var tail = new Model3DGroup();
        var tailRig = new Transform3DGroup();
        tailRig.Children.Add(new RotateTransform3D(_tailUp, -0.6, 0.2, 0));
        tailRig.Children.Add(new RotateTransform3D(_tailSide, -0.6, 0.2, 0));
        tail.Transform = tailRig;
        Add(tail, bodyMaterial, -0.82, 0.27, 0, 0.36, 0.13, 0.13, -25);
        Add(tail, bodyMaterial, -1.09, 0.47, 0, 0.27, 0.12, 0.12, -56);
        Add(tail, darkMaterial, -1.19, 0.68, 0, 0.19, 0.11, 0.11, -72);
        frame.Children.Add(tail);
        body.Children.Add(frame);

        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Color.FromRgb(150, 150, 150)));
        scene.Children.Add(new DirectionalLight(Colors.White, new Vector3D(-1, -2, -3)));
        scene.Children.Add(body);
        View.Camera = new OrthographicCamera(new Point3D(-0.05, 0.8, 5), new Vector3D(0, -0.12, -1), new Vector3D(0, 1, 0), 2.85);
        View.Children.Add(new ModelVisual3D { Content = scene });
        View.IsHitTestVisible = false;
    }

    internal void SetCoat(CatCoat coat)
    {
        Coat = coat;
        var (body, light, dark, eyes) = CatCoats.Colors(coat);
        _body.Color = body;
        _light.Color = light;
        _dark.Color = coat == CatCoat.Tuxedo ? body : dark;
        _eyeBrush.Color = eyes;
    }

    /// <summary>Simple walking or standing pose (kept for callers that do not run a <see cref="CatBrain"/>).</summary>
    internal void Pose(bool backwards, bool walking, bool vertical)
    {
        if (walking) _stride += 0.38;
        var swing = walking ? Math.Sin(_stride) * 25 : 0;
        for (var i = 0; i < _legs.Length; i++) _legs[i].Angle = i is 0 or 3 ? swing : -swing;
        _tailSide.Angle = 20 * Math.Sin(_stride * 0.4);
        var heading = (vertical ? 63 : -16) + (backwards ? 180 : 0);
        _turn.Angle += Math.IEEERemainder(heading - _turn.Angle, 360) * 0.36;
    }

    /// <summary>Poses the cat for what the brain is doing at <paramref name="now"/> (seconds). Upright on every edge.</summary>
    internal void Show(CatBrain brain, double now, bool vertical)
    {
        var dt = double.IsNaN(_lastNow) ? 0.05 : Math.Clamp(now - _lastNow, 0, 0.25);
        _lastNow = now;
        var elapsed = now - brain.ActionStart;
        var length = Math.Max(0.001, brain.ActionEnd - brain.ActionStart);
        var target = Target(brain.Action, elapsed, Math.Clamp(elapsed / length, 0, 1), length, now);
        var walking = brain.Moving && brain.Action != CatAction.Hop;
        if (walking) _stride += dt * 11;
        target.Walk = walking ? 1 : 0;
        _pose = _pose.Blend(target, 1 - Math.Exp(-dt / 0.11));
        Apply(_pose);
        var heading = (vertical ? 63 : -16) + (brain.Direction < 0 ? 180 : 0);
        var step = 600 * dt; // a half turn in 300 ms
        _heading += Math.Clamp(Math.IEEERemainder(heading - _heading, 360), -step, step);
        _turn.Angle = _heading;
    }

    private static Joints Target(CatAction action, double e, double p, double length, double now)
    {
        var sit = new Joints { Pitch = 26, Hind = -70, Lift = -0.05, Nod = -16, TailSide = 12 * Math.Sin(now * 1.4), TailUp = -4, PawL = -34, PawR = -34 };
        var swing = Math.Sin(Math.PI * p);
        switch (action)
        {
            case CatAction.Walk or CatAction.Follow:
                return new Joints { TailSide = 16 * Math.Sin(now * 5), TailUp = 6, Nod = 2 };
            case CatAction.Blink:
                sit.Blink = swing;
                return sit;
            case CatAction.EarFlick:
                sit.EarR = 34 * Math.Sin(p * Math.PI * 4) * (1 - p);
                return sit;
            case CatAction.Groom:
                sit.PawR = 100 + 10 * Math.Sin(e * 18);
                sit.Nod = -22 - 18 * Math.Min(1, e / 0.4);
                sit.Blink = 0.5;
                return sit;
            case CatAction.Stretch:
            {
                var s = Math.Min(1, Math.Min(e / 0.5, (length - e) / 0.5));
                return new Joints { Pitch = -16 * s, Lift = 0.04 * s, Nod = 14 * s, PawL = 52 * s, PawR = 52 * s, Hind = 12 * s, TailUp = 26 * s, TailSide = 6 * Math.Sin(now * 3) };
            }
            case CatAction.Sleep:
            {
                var s = Math.Min(1, Math.Min(e / 1.2, (length - e) / 1.0));
                return new Joints
                {
                    Pitch = 8 * s, Hind = -88 * s, Lift = -0.27 * s, Crouch = 1 - 0.2 * s + 0.02 * s * Math.Sin(now * 2.2), Nod = -40 * s, Blink = s,
                    PawL = -40 * s, PawR = -40 * s, TailSide = 75 * s, TailUp = -8 * s
                };
            }
            case CatAction.Peek:
                sit.Pitch = 6; sit.Hind = -20; sit.Nod = -4; sit.PawL = sit.PawR = 0; sit.Lift = 0;
                sit.Turn = 30 * swing; sit.Tilt = 12 * swing; sit.Wide = 1.1; sit.EarL = sit.EarR = -8;
                return sit;
            case CatAction.Hop:
                return new Joints { Lift = 0.34 * swing, Pitch = -8 + 16 * p, PawL = 38 * swing, PawR = 38 * swing, Hind = -30 * swing, TailUp = 18 * swing };
            case CatAction.Wave:
                sit.PawR = 125 + 16 * Math.Sin(e * 24);
                sit.Tilt = 8; sit.Nod = -10; sit.Pitch = 22;
                return sit;
            case CatAction.PerkUp:
            {
                var s = Math.Min(1, e / 0.25);
                return new Joints { Pitch = 6 * s, Nod = 10 * s, Wide = 1 + 0.2 * s, EarL = -10 * s, EarR = -10 * s, Lift = 0.04 * s, TailUp = 24 * s, TailSide = 14 * Math.Sin(now * 12) * s };
            }
            case CatAction.PawTap:
                return new Joints { PawR = 62 * swing, Nod = 4, TailSide = 6 * Math.Sin(now * 5) };
            case CatAction.Still:
                sit.TailSide = 0;
                return sit;
            default:
                return sit;
        }
    }

    private void Apply(Joints pose)
    {
        var swing = Math.Sin(_stride) * 27 * pose.Walk;
        _pitch.Angle = pose.Pitch;
        _lift.OffsetY = pose.Lift;
        _crouch.ScaleY = pose.Crouch;
        _nod.Angle = pose.Nod;
        _headTurn.Angle = pose.Turn;
        _tilt.Angle = pose.Tilt;
        _earLeft.Angle = pose.EarL;
        _earRight.Angle = pose.EarR;
        // A leg index is front-right 0, front-left 1, rear-right 2, rear-left 3: the diagonal pairs swing together, so the paws alternate.
        _legs[0].Angle = swing + pose.PawR;
        _legs[1].Angle = -swing + pose.PawL;
        _legs[2].Angle = -swing;
        _legs[3].Angle = swing;
        _legFold[2].Angle = _legFold[3].Angle = pose.Hind;
        _legFold[0].Angle = _legFold[1].Angle = -pose.Pitch * 0.8;
        _tailSide.Angle = pose.TailSide;
        _tailUp.Angle = pose.TailUp;
        var open = Math.Max(0.12, 1 - pose.Blink * 0.9);
        foreach (var eye in _eyes) { eye.ScaleY = open * pose.Wide; eye.ScaleX = pose.Wide; }
    }

    private static void Add(Model3DGroup group, Material material, double x, double y, double z,
                            double width, double height, double depth, double angle = 0)
    {
        var transform = new Transform3DGroup();
        transform.Children.Add(new ScaleTransform3D(width, height, depth));
        if (angle != 0) transform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), angle)));
        transform.Children.Add(new TranslateTransform3D(x, y, z));
        group.Children.Add(new GeometryModel3D(Sphere, material) { BackMaterial = material, Transform = transform });
    }

    private static MeshGeometry3D MakeSphere()
    {
        const int rings = 10, slices = 14;
        var mesh = new MeshGeometry3D();
        for (var row = 0; row <= rings; row++)
        for (var column = 0; column <= slices; column++)
        {
            var latitude = Math.PI * row / rings;
            var angle = 2 * Math.PI * column / slices;
            var normal = new Vector3D(Math.Sin(latitude) * Math.Cos(angle), Math.Cos(latitude), Math.Sin(latitude) * Math.Sin(angle));
            mesh.Positions.Add(new Point3D(normal.X, normal.Y, normal.Z));
            mesh.Normals.Add(normal);
            if (row == rings || column == slices) continue;
            var a = row * (slices + 1) + column;
            var b = a + slices + 1;
            foreach (var index in new[] { a, a + 1, b, a + 1, b + 1, b }) mesh.TriangleIndices.Add(index);
        }
        mesh.Freeze();
        return mesh;
    }
}
