using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Dockhaven.Services;

internal sealed class DockCat
{
    private static readonly MeshGeometry3D Sphere = MakeSphere();
    private readonly AxisAngleRotation3D[] _legs = new AxisAngleRotation3D[4];
    private readonly AxisAngleRotation3D _turn = new(new Vector3D(0, 1, 0), 0);
    private readonly AxisAngleRotation3D _tail = new(new Vector3D(1, 0, 0), 0);
    private double _stride;

    internal Viewport3D View { get; } = new();

    internal DockCat()
    {
        var ginger = new DiffuseMaterial(Brushes.Peru);
        var cream = new DiffuseMaterial(Brushes.PeachPuff);
        var dark = new DiffuseMaterial(Brushes.SaddleBrown);
        var eyes = new DiffuseMaterial(Brushes.DarkSlateGray);
        var body = new Model3DGroup { Transform = new RotateTransform3D(_turn) };
        Add(body, ginger, 0, 0.07, 0, 0.78, 0.31, 0.34);
        Add(body, cream, 0.44, -0.01, 0, 0.36, 0.28, 0.28);
        Add(body, ginger, 0.69, 0.32, 0, 0.35, 0.32, 0.33);
        Add(body, cream, 0.94, 0.22, 0, 0.19, 0.13, 0.23);
        Add(body, dark, 1.1, 0.25, 0, 0.06, 0.045, 0.08);
        foreach (var side in new[] { -1, 1 })
        {
            var ear = new MeshGeometry3D
            {
                Positions = [new(0.51, 0.43, side * 0.32), new(0.84, 0.44, side * 0.23), new(0.63, 0.86, side * 0.25), new(0.57, 0.48, side * 0.10)],
                TriangleIndices = [0, 1, 2, 0, 2, 3, 1, 3, 2, 0, 3, 1]
            };
            body.Children.Add(new GeometryModel3D(ear, ginger) { BackMaterial = ginger });
            Add(body, eyes, 0.86, 0.38, side * 0.26, 0.052, 0.068, 0.04);
        }

        for (var i = 0; i < _legs.Length; i++)
        {
            var x = i < 2 ? 0.44 : -0.48;
            var z = i % 2 == 0 ? 0.22 : -0.22;
            var pivot = _legs[i] = new AxisAngleRotation3D(new Vector3D(0, 0, 1), 0);
            var leg = new Model3DGroup { Transform = new RotateTransform3D(pivot, x, -0.04, z) };
            Add(leg, ginger, x, -0.26, z, 0.115, 0.29, 0.105);
            Add(leg, cream, x + 0.06, -0.52, z, 0.14, 0.085, 0.115);
            body.Children.Add(leg);
        }

        var tail = new Model3DGroup { Transform = new RotateTransform3D(_tail, -0.61, 0.2, 0) };
        Add(tail, ginger, -0.83, 0.27, 0, 0.34, 0.10, 0.10, -25);
        Add(tail, ginger, -1.10, 0.46, 0, 0.25, 0.09, 0.09, -56);
        Add(tail, dark, -1.20, 0.62, 0, 0.15, 0.075, 0.075, -68);
        body.Children.Add(tail);
        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Color.FromRgb(140, 140, 140)));
        scene.Children.Add(new DirectionalLight(Colors.White, new Vector3D(-1, -2, -3)));
        scene.Children.Add(body);
        View.Camera = new OrthographicCamera(new Point3D(0, 1.1, 5), new Vector3D(0, -0.20, -1), new Vector3D(0, 1, 0), 2.9);
        View.Children.Add(new ModelVisual3D { Content = scene });
    }

    internal void Pose(bool backwards, bool walking, bool vertical)
    {
        if (walking) _stride += 0.38;
        var swing = walking ? Math.Sin(_stride) * 25 : 0;
        for (var i = 0; i < _legs.Length; i++) _legs[i].Angle = i is 0 or 3 ? swing : -swing;
        _tail.Angle = 20 * Math.Sin(_stride * 0.4);
        var heading = (vertical ? 63 : -16) + (backwards ? 180 : 0);
        _turn.Angle += Math.IEEERemainder(heading - _turn.Angle, 360) * 0.36;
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
