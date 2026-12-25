using System.IO;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

/// <summary>The wheel over the music card's open list, on made-up events.</summary>
public class InputHooksWheelTests
{
    private const uint Move = 0x200, Wheel = 0x20A, Down120 = unchecked((uint)(-120 << 16));

    [Fact]
    public void AWheelStepOverTheListIsTakenAndHandedOn_EveryOtherEventPasses()
    {
        using var system = new FakeHooks();
        var steps = new List<int>();
        var list = new WheelOverList(steps.Add);
        using var mouse = system.Host.Mouse(list.OnMouse);

        Assert.False(system.Point(Wheel, 150, 250, Down120)); // the card has not said yet where the list is
        list.Cover(100, 200, 300, 400);
        Assert.True(system.Point(Wheel, 100, 200, Down120));
        Assert.True(system.Point(Wheel, 299, 399, 240 << 16));
        foreach (var (x, y) in new[] { (99, 250), (300, 250), (150, 199), (150, 400) })
            Assert.False(system.Point(Wheel, x, y, Down120));
        Assert.False(system.Point(Move, 150, 250));
        Assert.False(system.Point(0x201, 150, 250));
        Assert.Equal([-120, 240], steps);

        list.Clear();
        Assert.False(system.Point(Wheel, 150, 250, Down120));
    }

    [Fact]
    public void ARightToLeftListHasItsCornersSwapped()
    {
        var steps = new List<int>();
        var list = new WheelOverList(steps.Add);
        list.Cover(300, 200, 100, 400);
        Assert.True(list.OnMouse(new HookMouse(Wheel, 150, 250, Down120)));
    }

    [Fact]
    public void NothingButTheHostAsksWindowsForAHook()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        var callers = Directory.EnumerateFiles(root!, "*.cs", SearchOption.AllDirectories)
            .Select(file => (File: file, Relative: Path.GetRelativePath(root!, file)))
            .Where(item => !new[] { @"Tests\", @"obj\", @"bin\", @".claude\", @"artifacts\" }
                .Any(skip => item.Relative.StartsWith(skip, StringComparison.OrdinalIgnoreCase)))
            .Where(item => File.ReadAllText(item.File).Contains("SetWindowsHookEx", StringComparison.Ordinal))
            .Select(item => item.Relative);
        Assert.Equal([@"Services\InputHooks.cs"], callers);
    }
}
