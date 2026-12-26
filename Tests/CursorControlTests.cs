using System.IO;
using System.Runtime.InteropServices;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Stands in for the pointer of this PC, which no test may change.</summary>
internal sealed class FakePointer : CursorControl.ISystem
{
    internal readonly List<string> Calls = [];
    internal bool Refuses;
    internal Action? Changing;

    public void Hide() { Changing?.Invoke(); Calls.Add("hide"); }
    public void Enlarge(int times) { Changing?.Invoke(); Calls.Add("enlarge " + times); }
    public bool Reload() { Calls.Add("reload"); return !Refuses; }
}

public sealed class CursorControlTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dockhaven-pointer-");
    private readonly FakePointer _system = new();
    private string Journal => Path.Combine(_folder.FullName, CursorControl.JournalName);

    private CursorControl Control() => new(_system, Journal);

    public void Dispose() => _folder.Delete(true);

    [Fact]
    public void TheWayBackIsWrittenDownBeforeThePointerIsTouched()
    {
        var there = false;
        _system.Changing = () => there = File.Exists(Journal);
        Control().Hide();
        Assert.True(there);
        Assert.Equal(["hide"], _system.Calls);
    }

    [Fact]
    public void WhatCannotBeWrittenDownIsNotDone()
    {
        Directory.CreateDirectory(Journal); // a folder stands where the file would go
        var control = Control();
        control.Hide();
        control.Grow();
        Assert.Empty(_system.Calls);
    }

    [Fact]
    public void PuttingBackReloadsOnceAndOnlyAfterAChange()
    {
        var control = Control();
        control.Restore();
        Assert.Empty(_system.Calls);
        control.Grow();
        control.Restore();
        control.Restore();
        Assert.Equal(["enlarge 6", "reload"], _system.Calls);
    }

    /// <summary>Windows hands out the pointer as it is now: growing a hidden one would grow nothing.</summary>
    [Fact]
    public void GrowingAHiddenPointerFetchesItFirst()
    {
        var control = Control();
        control.Hide();
        control.Grow();
        control.Grow(); // already large
        control.Hide();
        Assert.Equal(["hide", "reload", "enlarge 6", "hide"], _system.Calls);
        Assert.True(control.Hidden);
    }

    [Fact]
    public void SwitchingOffPutsBackAndForgets()
    {
        var control = Control();
        control.Hide();
        control.Release();
        Assert.Equal(["hide", "reload"], _system.Calls);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void ARefusedReloadIsNotForgotten()
    {
        var control = Control();
        control.Hide();
        _system.Refuses = true;
        control.Release();
        Assert.True(File.Exists(Journal));
        _system.Refuses = false;
        control.Restore();
        Assert.Equal(["hide", "reload", "reload"], _system.Calls);
    }

    [Fact]
    public void TheNextStartAfterACrashPutsThePointerBack()
    {
        Control().Hide(); // and no more: the dock is gone
        CursorControl.RecoverAfterCrash(_system, Journal);
        Assert.Equal(["hide", "reload"], _system.Calls);
        Assert.False(File.Exists(Journal));
        CursorControl.RecoverAfterCrash(_system, Journal);
        Assert.Equal(2, _system.Calls.Count);
    }

    [Theory]
    [InlineData(32, 32, 192)]
    [InlineData(32, 48, 256)] // 150 % scaling: 288 is more than Windows draws
    [InlineData(64, 32, 256)] // a large pointer chosen in Windows
    public void SixTimesThePointerUpToWhatWindowsDraws(int chosen, int scaled, int size) => Assert.Equal(size, CursorControl.Size(chosen, scaled, 6));

    /// <summary>The pictures the real implementation hands to Windows, made and thrown away here: nothing is set.</summary>
    [Fact]
    public void TheRealPicturesAreTheSizeAsked()
    {
        foreach (var id in CursorControl.Win32.Ids)
        {
            var cursor = CursorControl.Win32.Copy(id, 192);
            Assert.NotEqual(0, cursor);
            Assert.Equal(192, Width(cursor));
            DestroyCursor(cursor);
        }
        var blank = CursorControl.Win32.Blank();
        Assert.NotEqual(0, blank);
        DestroyCursor(blank);
    }

    private static int Width(nint cursor)
    {
        Assert.True(GetIconInfo(cursor, out var info));
        var picture = new Bitmap();
        GetObjectW(info.Colour != 0 ? info.Colour : info.Mask, Marshal.SizeOf<Bitmap>(), out picture);
        DeleteObject(info.Mask);
        if (info.Colour != 0) DeleteObject(info.Colour);
        return picture.Width;
    }

    [DllImport("user32.dll")] private static extern bool DestroyCursor(nint cursor);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(nint icon, out IconInfo info);
    [DllImport("gdi32.dll")] private static extern int GetObjectW(nint handle, int size, out Bitmap picture);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [StructLayout(LayoutKind.Sequential)] private struct IconInfo { public int Icon, X, Y; public nint Mask, Colour; }
    [StructLayout(LayoutKind.Sequential)] private struct Bitmap { public int Type, Width, Height, WidthBytes; public ushort Planes, Bits; public nint Data; }
}
