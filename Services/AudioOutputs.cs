using System.Runtime.InteropServices;

namespace Dockhaven.Services;

public sealed record AudioOutput(string Id, string Name, bool IsDefault);

/// <summary>
/// Lists the active speakers, headphones and monitors and switches the default one.
/// Windows has no documented call for setting the default device. This uses the undocumented
/// IPolicyConfig COM interface (the one Windows' own Sound settings use; it has kept the same layout from Windows Vista to Windows 11).
/// Any failure is returned as a message, never swallowed.
/// </summary>
public static class AudioOutputs
{
    /// <summary>
    /// A Bluetooth headset shows up twice while it is connected: "Headphones (X)" (stereo) and "Headset (X Hands-Free)" (calls).
    /// The Hands-Free copy is hidden when a stereo copy of the same device exists. Pure, so it can be tested.
    /// </summary>
    public static IReadOnlyList<AudioOutput> HideHandsFreeTwins(IReadOnlyList<AudioOutput> outputs)
    {
        static string Core(string name)
        {
            var open = name.IndexOf('(');
            var close = name.LastIndexOf(')');
            var inner = open >= 0 && close > open ? name[(open + 1)..close] : name;
            return inner.Replace("Hands-Free", "", StringComparison.OrdinalIgnoreCase).Replace("AG Audio", "", StringComparison.OrdinalIgnoreCase).Trim();
        }
        bool IsHandsFree(AudioOutput o) => o.Name.Contains("Hands-Free", StringComparison.OrdinalIgnoreCase);
        return outputs.Where(o => !(IsHandsFree(o) && !o.IsDefault
            && outputs.Any(other => other != o && !IsHandsFree(other) && Core(other.Name).Equals(Core(o.Name), StringComparison.OrdinalIgnoreCase)))).ToList();
    }

    /// <summary>Active render devices, default first. Empty when there is no audio device or Windows refused.</summary>
    public static IReadOnlyList<AudioOutput> List(out string? problem)
    {
        problem = null;
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            Check(enumerator.GetDefaultAudioEndpoint(0, 1, out var defaultDevice), true);
            string? defaultId = null;
            if (defaultDevice is not null) { defaultDevice.GetId(out defaultId); }
            Check(enumerator.EnumAudioEndpoints(0, 1, out var collection), false);
            collection!.GetCount(out var count);
            var list = new List<AudioOutput>();
            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out var device) != 0 || device is null) continue;
                device.GetId(out var id);
                list.Add(new AudioOutput(id, FriendlyName(device), id == defaultId));
            }
            return HideHandsFreeTwins(list).OrderByDescending(o => o.IsDefault).ThenBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            problem = ex.Message;
            AppLog.Write("Audio outputs: " + ex.Message);
            return [];
        }
    }

    /// <summary>Makes <paramref name="id"/> the default for every role (apps, media, calls). Null on success, otherwise why not.</summary>
    public static string? SetDefault(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 200) return "Invalid device";
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            foreach (var role in new[] { 0, 1, 2 }) // console, multimedia, communications
            {
                var hr = policy.SetDefaultEndpoint(id, role);
                if (hr != 0) return "Windows refused (0x" + hr.ToString("X8") + ")";
            }
            return null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            AppLog.Write("Audio output switch: " + ex.Message);
            return ex.Message;
        }
    }

    private static void Check(int hr, bool allowNoDevice)
    {
        if (hr == 0 || (allowNoDevice && hr == unchecked((int)0x80070490))) return; // E_NOTFOUND: no device
        Marshal.ThrowExceptionForHR(hr);
    }

    private static string FriendlyName(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) != 0 || store is null) return "?";
        var key = new PropertyKey { FormatId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), PropertyId = 14 };
        if (store.GetValue(ref key, out var value) != 0) return "?";
        try { return value.Vt == 31 && value.Pointer != 0 ? Marshal.PtrToStringUni(value.Pointer) ?? "?" : "?"; }
        finally { PropVariantClear(ref value); }
    }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);

    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid FormatId; public int PropertyId; }
    [StructLayout(LayoutKind.Sequential)] private struct PropVariant { public ushort Vt; public ushort R1, R2, R3; public nint Pointer; public nint Extra; }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumerator;
    [ComImport, Guid("294935CE-F637-4E7C-A41B-AB255460B862")] private class PolicyConfigClient;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection? devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice? device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, nint activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore? store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    /// <summary>The Vista-layout IPolicyConfig; only SetDefaultEndpoint is called, the others are placeholders that keep the vtable in order.</summary>
    [ComImport, Guid("568B9108-44BF-40B4-9006-86AFE5B5A620"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(nint a, nint b);
        [PreserveSig] int GetDeviceFormat(nint a, int b, nint c);
        [PreserveSig] int ResetDeviceFormat(nint a);
        [PreserveSig] int SetDeviceFormat(nint a, nint b, nint c);
        [PreserveSig] int GetProcessingPeriod(nint a, int b, nint c, nint d);
        [PreserveSig] int SetProcessingPeriod(nint a, nint b);
        [PreserveSig] int GetShareMode(nint a, nint b);
        [PreserveSig] int SetShareMode(nint a, nint b);
        [PreserveSig] int GetPropertyValue(nint a, nint b, nint c);
        [PreserveSig] int SetPropertyValue(nint a, nint b, nint c);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
        [PreserveSig] int SetEndpointVisibility(nint a, int b);
    }
}
