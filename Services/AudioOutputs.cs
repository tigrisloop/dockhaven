using System.Runtime.InteropServices;

namespace Dockhaven.Services;

public sealed record AudioOutput(string Id, string Name, bool IsDefault, bool Headphones = false);

/// <summary>
/// Lists the active speakers, headphones and monitors and switches the default one.
/// Windows has no documented call for setting the default device. This uses the undocumented
/// IPolicyConfig COM interface (the one Windows' own Sound settings use; it has kept the same layout from Windows 7 to Windows 11).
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

    /// <summary>Active render devices by name (a fixed order: the list does not jump when another one is chosen). Empty when there is no audio device or Windows refused.</summary>
    public static IReadOnlyList<AudioOutput> List(out string? problem)
    {
        problem = null;
        try
        {
            var enumerator = Enumerator();
            var defaultId = DefaultId(enumerator, 1);
            Check(enumerator.EnumAudioEndpoints(0, 1, out var collection), false);
            collection!.GetCount(out var count);
            var list = new List<AudioOutput>();
            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out var device) != 0 || device is null) continue;
                device.GetId(out var id);
                var (name, headphones) = Describe(device);
                list.Add(new AudioOutput(id, name, id == defaultId, headphones));
            }
            return HideHandsFreeTwins(list).OrderBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        // Every failure: Windows' refusals arrive as many types (E_ACCESSDENIED, E_INVALIDARG…), and the panel reads this list whenever it is drawn.
        catch (Exception ex)
        {
            problem = ex.Message;
            AppLog.Write("Audio outputs: " + ex.Message);
            return [];
        }
    }

    /// <summary>What a default device is for: apps and system sounds, media, calls.</summary>
    internal static readonly int[] Roles = [0, 1, 2];

    /// <summary>The default output's id for a role, or null when there is no output.</summary>
    internal static string? DefaultId(int role) => DefaultId(Enumerator(), role);

    private static string? DefaultId(IMMDeviceEnumerator enumerator, int role)
    {
        Check(enumerator.GetDefaultAudioEndpoint(0, role, out var device), true);
        if (device is null) return null;
        device.GetId(out var id);
        return id;
    }

    /// <summary>
    /// Windows hands every caller in the process the same enumerator and .NET gives back the wrapper it already made for it (the volume
    /// watcher holds one). It is made by its class id: made through a [ComImport] class, that existing wrapper cannot be cast.
    /// </summary>
    private static IMMDeviceEnumerator Enumerator() =>
        (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), throwOnError: true)!)!;

    /// <summary>Makes <paramref name="id"/> the default for the given roles, or for every role. Null when Windows switched, otherwise why not (for the log).</summary>
    public static string? SetDefault(string id, params int[] roles)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 200) return "Invalid device";
        try
        {
            var policy = (IPolicyConfig)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"), throwOnError: true)!)!;
            if (roles.Length == 0) roles = Roles;
            foreach (var role in roles)
            {
                var hr = policy.SetDefaultEndpoint(id, role);
                if (hr != 0) return "Windows refused (0x" + hr.ToString("X8") + ")";
            }
            // Windows' answer is not taken on trust: the default is read back.
            if (roles.Any(role => DefaultId(role) != id)) return "Windows kept another device";
            return null;
        }
        catch (Exception ex) // any type: the caller shows its message whatever Windows threw
        {
            return ex.Message;
        }
    }

    private static void Check(int hr, bool allowNoDevice)
    {
        if (hr == 0 || (allowNoDevice && hr == unchecked((int)0x80070490))) return; // E_NOTFOUND: no device
        Marshal.ThrowExceptionForHR(hr);
    }

    /// <summary>The full name ("Speakers (Realtek Audio)") and whether Windows says it is worn on the head (form factor headphones 3 or headset 5).</summary>
    private static (string Name, bool Headphones) Describe(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) != 0 || store is null) return ("?", false);
        var name = Read(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14, value => value.Vt == 31 && value.Pointer != 0 ? Marshal.PtrToStringUni(value.Pointer) : null);
        var form = Read(new Guid("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), 0, value => value.Vt == 19 ? ((uint)value.Pointer).ToString() : null);
        return (name ?? "?", form is "3" or "5");

        string? Read(Guid format, int id, Func<PropVariant, string?> text)
        {
            var key = new PropertyKey { FormatId = format, PropertyId = id };
            if (store.GetValue(ref key, out var value) != 0) return null;
            try { return text(value); }
            finally { PropVariantClear(ref value); }
        }
    }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);

    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid FormatId; public int PropertyId; }
    [StructLayout(LayoutKind.Sequential)] private struct PropVariant { public ushort Vt; public ushort R1, R2, R3; public nint Pointer; public nint Extra; }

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

    /// <summary>
    /// IPolicyConfig of Windows 7 and later. Only SetDefaultEndpoint is called; the others are placeholders that keep it in its place (the 11th).
    /// The Vista interface (568B9108) has no ResetDeviceFormat, so with this list its 11th call would be SetEndpointVisibility.
    /// </summary>
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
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
