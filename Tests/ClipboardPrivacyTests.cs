using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using Dockhaven.Widgets;
using DataObject = System.Windows.DataObject;

namespace Dockhaven.Tests;

/// <summary>
/// The clipboard history skips what an app marks as private. The clipboard here is a stand-in that holds raw bytes per format,
/// so WPF converts them the way it converts the real one and the user's clipboard is never read or written.
/// </summary>
public class ClipboardPrivacyTests
{
    private const string Monitor = "ExcludeClipboardContentFromMonitorProcessing";
    private const string History = "CanIncludeInClipboardHistory";

    private static bool IsPrivate(params (string Format, byte[]? Bytes)[] formats) =>
        ClipboardWidget.IsPrivate(new DataObject(new OleClipboard(formats)));

    private static byte[] Dword(int value) => BitConverter.GetBytes(value);

    [Fact]
    public void ACopyWithoutAMarkIsKept() => Assert.False(IsPrivate((DataFormats.UnicodeText, [(byte)'a', 0, 0, 0])));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void TheMonitorMarkMakesItPrivateWhateverItHolds(int value) => Assert.True(IsPrivate((Monitor, Dword(value))));

    [Fact]
    public void HistoryZeroIsPrivate() => Assert.True(IsPrivate((History, Dword(0))));

    [Fact]
    public void HistoryOneIsKept() => Assert.False(IsPrivate((History, Dword(1))));

    [Fact]
    public void TheMonitorMarkWinsOverHistoryOne() => Assert.True(IsPrivate((History, Dword(1)), (Monitor, Dword(0))));

    [Fact]
    public void AHistoryValueThatCannotBeFetchedIsPrivate() => Assert.True(IsPrivate((History, null)));

    [Fact]
    public void AHistoryValueShorterThanANumberIsPrivate() => Assert.True(IsPrivate((History, [1, 0])));

    [Fact]
    public void AHistoryValueThatIsNeitherZeroNorOneIsPrivate() => Assert.True(IsPrivate((History, Dword(2))));

    /// <summary>Offers each format as a memory block, as the Windows clipboard does. A format without bytes is announced but fails when fetched.</summary>
    private sealed class OleClipboard((string Format, byte[]? Bytes)[] formats) : System.Runtime.InteropServices.ComTypes.IDataObject
    {
        private const int Unknown = unchecked((int)0x80040064); // DV_E_FORMATETC

        private int Find(FORMATETC wanted) => (wanted.tymed & TYMED.TYMED_HGLOBAL) == 0 ? -1
            : Array.FindIndex(formats, f => unchecked((short)DataFormats.GetDataFormat(f.Format).Id) == wanted.cfFormat);

        public int QueryGetData(ref FORMATETC format) => Find(format) < 0 ? Unknown : 0;

        public void GetData(ref FORMATETC format, out STGMEDIUM medium)
        {
            var index = Find(format);
            if (index < 0 || formats[index].Bytes is not { } bytes) throw new COMException("not available", Unknown);
            var memory = Marshal.AllocHGlobal(bytes.Length); // released by WPF with the medium
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = memory };
        }

        public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => throw new NotImplementedException();
        public int GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut) => throw new NotImplementedException();
        public void SetData(ref FORMATETC formatIn, ref STGMEDIUM medium, bool release) => throw new NotImplementedException();
        public IEnumFORMATETC EnumFormatEtc(DATADIR direction) => throw new NotImplementedException();
        public int DAdvise(ref FORMATETC pFormatetc, ADVF advf, IAdviseSink adviseSink, out int connection) => throw new NotImplementedException();
        public void DUnadvise(int connection) => throw new NotImplementedException();
        public int EnumDAdvise(out IEnumSTATDATA? enumAdvise) => throw new NotImplementedException();
    }
}
