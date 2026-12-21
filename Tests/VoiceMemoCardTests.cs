using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

public class VoiceMemoCardTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    private static int NestedButtons(DependencyObject node, bool insideButton = false)
    {
        var count = 0;
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        {
            var isButton = child is Button;
            if (isButton && insideButton) count++;
            count += NestedButtons(child, insideButton || isButton);
        }
        return count;
    }

    [Fact]
    public void ARecordingRowHasNoButtonInsideAButton() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var folder = Directory.CreateTempSubdirectory("dh-memo");
        try
        {
            var path = Path.Combine(folder.FullName, "memo one.m4a");
            File.WriteAllBytes(path, [0]);
            using var widget = new VoiceMemoWidget { Current = new WidgetSettings { MemoFolder = folder.FullName } };
            var row = (FrameworkElement)typeof(VoiceMemoWidget).GetMethod("Row", Any)!.Invoke(widget, [new FileInfo(path)])!;
            Assert.Equal(0, NestedButtons(row));
            Assert.Equal(3, LogicalTreeHelper.GetChildren(row).OfType<Button>().Count()); // open, rename, delete
        }
        finally { folder.Delete(true); }
    });

    [Fact]
    public void AFolderThatCannotBeReadGivesAnEmptyListNotAnException()
    {
        var recordings = typeof(VoiceMemoWidget).GetMethod("Recordings", Any)!;
        foreach (var folder in new[] { "", "Z:\\no\\such\\folder", "bad|name?:\\x", new string('a', 400) })
            Assert.Empty((List<FileInfo>)recordings.Invoke(null, [folder])!);
    }
}
