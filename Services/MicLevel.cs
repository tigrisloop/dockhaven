using System.Runtime.InteropServices;

namespace Dockhaven.Services;

/// <summary>The loudness (0 to 1) now at the default microphone, from Windows Core Audio's peak meter. Only read while a recording runs.</summary>
internal sealed class MicLevel : IDisposable
{
    private IAudioMeterInformation? _meter;

    internal MicLevel()
    {
        try
        {
            // Made by its class id, not through a [ComImport] class: see AudioOutputs.Enumerator.
            var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), throwOnError: true)!)!;
            if (enumerator.GetDefaultAudioEndpoint(1 /* eCapture */, 0 /* eConsole */, out var device) != 0) return;
            var iid = typeof(IAudioMeterInformation).GUID;
            if (device.Activate(ref iid, 0x17 /* CLSCTX_ALL */, 0, out var meter) == 0) _meter = (IAudioMeterInformation)meter;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { AppLog.Write($"Mic level: {ex.Message}"); }
    }

    internal float Peak()
    {
        try { return _meter is not null && _meter.GetPeakValue(out var peak) == 0 ? Math.Clamp(peak, 0f, 1f) : 0f; }
        catch (COMException) { return 0f; }
    }

    public void Dispose()
    {
        if (_meter is not null) Marshal.ReleaseComObject(_meter);
        _meter = null;
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out nint devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }
}
